; Ascent Sync Tool installer - Inno Setup 6 (https://jrsoftware.org/isdl.php)
; Build:  .\AscentSyncTool\build.ps1   (passes /DAppVersion from MainForm.Version)
; Output: Installer\Output\AscentSyncSetup.exe
;
; Settings (legacy SQL Server login + API key) live in {app}\AscentSyncTool.exe.config.
;   - First install: two wizard pages ask for them, test them, and write the file.
;   - Upgrade (file already there): the pages are skipped and the file is left untouched.
;   - Change them later: run the setup with  /RECONFIGURE  (pages shown, pre-filled with current values).
; The config file is NOT part of [Files], so an upgrade can never overwrite it. If a future version
; needs new config entries, add them to WriteConfig AND make the app fall back to a default when missing.

#define AppName "Ascent Sync Tool"
#ifndef AppVersion
  #define AppVersion "1.0"
#endif
#define AppExe  "AscentSyncTool.exe"

[Setup]
AppId={{7DCCD03D-642D-4326-9C93-B97E60915284}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=Ascent Info Solutions
DefaultDirName={autopf}\Ascent Sync Tool
DefaultGroupName=Ascent Sync Tool
DisableProgramGroupPage=yes
UsePreviousAppDir=yes
OutputDir=Output
OutputBaseFilename=AscentSyncSetup
SetupIconFile=..\Assets\sync.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
MinVersion=6.1sp1
CloseApplications=yes

[Files]
Source: "..\bin\Release\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\bin\Release\*.dll";     DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}";           Filename: "{app}\{#AppExe}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
; Always created (public desktop, so every Windows user on the PC sees it); removed on uninstall.
Name: "{autodesktop}\{#AppName}";     Filename: "{app}\{#AppExe}"

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName} now"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
var
  DbPage, ApiPage: TInputQueryWizardPage;
  Reconfigure, Prefilled: Boolean;
  ReceiptBatch, StudentBatch: String;

function ConfigPath(): String;
begin
  Result := ExpandConstant('{app}\{#AppExe}.config');
end;

{ ---------- string helpers ---------- }

function XmlEsc(S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '&', '&amp;', True);
  StringChangeEx(Result, '<', '&lt;', True);
  StringChangeEx(Result, '>', '&gt;', True);
  StringChangeEx(Result, '"', '&quot;', True);
  StringChangeEx(Result, '''', '&apos;', True);
end;

function XmlUnesc(S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '&quot;', '"', True);
  StringChangeEx(Result, '&apos;', '''', True);
  StringChangeEx(Result, '&lt;', '<', True);
  StringChangeEx(Result, '&gt;', '>', True);
  StringChangeEx(Result, '&amp;', '&', True);
end;

{ Quote a connection-string value when it contains ; or quotes or edge spaces. }
function CsVal(S: String): String;
begin
  if (Pos(';', S) > 0) or (Pos('"', S) > 0) or (Pos('''', S) > 0) or (S <> Trim(S)) then
  begin
    StringChangeEx(S, '"', '""', True);
    Result := '"' + S + '"';
  end else
    Result := S;
end;

function NormUrl(S: String): String;
begin
  Result := Trim(S);
  if (Result <> '') and (Copy(Result, Length(Result), 1) <> '/') then Result := Result + '/';
end;

function LastPos(const Sub, S: String): Integer;
var P, Off: Integer; Rest: String;
begin
  Result := 0; Off := 0; Rest := S;
  repeat
    P := Pos(Sub, Rest);
    if P > 0 then
    begin
      Result := Off + P;
      Off := Off + P;
      Rest := Copy(Rest, P + 1, MaxInt);
    end;
  until P = 0;
end;

{ Value of Attr="..." appearing after position From. }
function AttrAfter(const S: String; From: Integer; const Attr: String): String;
var T: String; P: Integer;
begin
  Result := '';
  T := Copy(S, From, MaxInt);
  P := Pos(Attr + '="', T);
  if P = 0 then Exit;
  T := Copy(T, P + Length(Attr) + 2, MaxInt);
  P := Pos('"', T);
  if P > 0 then Result := XmlUnesc(Copy(T, 1, P - 1));
end;

{ Value for one of two key names in a connection string (best effort, for pre-filling). }
function CsGet(Cs, Key1, Key2: String): String;
var Part, K, V: String; P, E: Integer;
begin
  Result := '';
  while Cs <> '' do
  begin
    P := Pos(';', Cs);
    if P = 0 then begin Part := Cs; Cs := ''; end
    else begin Part := Copy(Cs, 1, P - 1); Cs := Copy(Cs, P + 1, MaxInt); end;
    E := Pos('=', Part);
    if E > 0 then
    begin
      K := Lowercase(Trim(Copy(Part, 1, E - 1)));
      V := Trim(Copy(Part, E + 1, MaxInt));
      if (Length(V) >= 2) and (Copy(V, 1, 1) = '"') and (Copy(V, Length(V), 1) = '"') then
      begin
        V := Copy(V, 2, Length(V) - 2);
        StringChangeEx(V, '""', '"', True);
      end;
      if (K = Key1) or (K = Key2) then begin Result := V; Exit; end;
    end;
  end;
end;

{ ---------- setup flow ---------- }

function InitializeSetup(): Boolean;
var R: Cardinal;
begin
  Reconfigure := Pos('/RECONFIGURE', Uppercase(GetCmdTail)) > 0;
  ReceiptBatch := '100';
  StudentBatch := '100';
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', R) and (R >= 528040);
  if not Result then
    SuppressibleMsgBox('Ascent Sync Tool needs Microsoft .NET Framework 4.8.' + #13#10 + #13#10 +
      'Install it from https://dotnet.microsoft.com/download/dotnet-framework/net48 and run this setup again.',
      mbCriticalError, MB_OK, IDOK);
end;

procedure InitializeWizard();
begin
  DbPage := CreateInputQueryPage(wpSelectDir,
    'School database',
    'Which SQL Server database does the old school software use?',
    'Enter the SQL Server and database name. Leave "SQL user" blank to sign in with Windows ' +
    '(the Windows account that will run the tool needs access to the database).');
  DbPage.Add('SQL Server (for example .\SQLEXPRESS or SCHOOL-PC):', False);
  DbPage.Add('Database name:', False);
  DbPage.Add('SQL user (blank = Windows login):', False);
  DbPage.Add('SQL password:', True);

  ApiPage := CreateInputQueryPage(DbPage.ID,
    'Ascent connection',
    'Connect the tool to the school''s Ascent account',
    'Paste the integration API key you received from the Ascent team.');
  ApiPage.Add('API address:', False);
  ApiPage.Add('API key:', False);
  ApiPage.Values[0] := 'https://edu-care.in/api/';
end;

procedure Prefill();
var Raw: AnsiString; X, Cs: String; P: Integer;
begin
  if not LoadStringFromFile(ConfigPath, Raw) then Exit;
  X := String(Raw);
  P := LastPos('name="LegacyDb"', X);
  if P > 0 then
  begin
    Cs := AttrAfter(X, P, 'connectionString');
    DbPage.Values[0] := CsGet(Cs, 'server', 'data source');
    DbPage.Values[1] := CsGet(Cs, 'database', 'initial catalog');
    DbPage.Values[2] := CsGet(Cs, 'user id', 'uid');
    DbPage.Values[3] := CsGet(Cs, 'password', 'pwd');
  end;
  P := LastPos('key="ApiBaseUrl"', X);
  if P > 0 then ApiPage.Values[0] := AttrAfter(X, P, 'value');
  P := LastPos('key="ApiKey"', X);
  if P > 0 then ApiPage.Values[1] := AttrAfter(X, P, 'value');
  if ApiPage.Values[1] = 'PASTE-YOUR-KEY-HERE' then ApiPage.Values[1] := '';
  P := LastPos('key="ReceiptBatchSize"', X);
  if P > 0 then ReceiptBatch := AttrAfter(X, P, 'value');
  P := LastPos('key="StudentBatchSize"', X);
  if P > 0 then StudentBatch := AttrAfter(X, P, 'value');
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if (PageID = DbPage.ID) or (PageID = ApiPage.ID) then
    Result := FileExists(ConfigPath) and not Reconfigure;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = DbPage.ID) and not Prefilled then
  begin
    Prefilled := True;
    if FileExists(ConfigPath) then Prefill();
  end;
end;

function OleDbConnString(const Provider: String): String;
begin
  Result := 'Provider=' + Provider + ';Data Source=' + CsVal(Trim(DbPage.Values[0])) +
            ';Initial Catalog=' + CsVal(Trim(DbPage.Values[1])) + ';';
  if Trim(DbPage.Values[2]) = '' then
    Result := Result + 'Integrated Security=SSPI;'
  else
    Result := Result + 'User ID=' + CsVal(Trim(DbPage.Values[2])) + ';Password=' + CsVal(DbPage.Values[3]) + ';';
end;

function TryOpen(const Cs: String; var Err: String): Boolean;
var Conn: Variant;
begin
  Result := False;
  try
    Conn := CreateOleObject('ADODB.Connection');
    Conn.ConnectionTimeout := 10;
    Conn.Open(Cs);
    Conn.Close;
    Result := True;
  except
    Err := GetExceptionMessage;
  end;
end;

function TestSql(var Err: String): Boolean;
var Err2: String;
begin
  Result := TryOpen(OleDbConnString('SQLOLEDB'), Err);
  { Newer driver, for servers that only accept TLS 1.2 }
  if not Result then
    Result := TryOpen(OleDbConnString('MSOLEDBSQL'), Err2);
end;

function TestApi(var Err: String): Boolean;
var Http: Variant; Status: Integer;
begin
  Result := False;
  try
    Http := CreateOleObject('WinHttp.WinHttpRequest.5.1');
    Http.SetTimeouts(10000, 10000, 20000, 20000);
    Http.Open('GET', NormUrl(ApiPage.Values[0]) + 'school/master/academic-years?activeOnly=true', False);
    Http.SetRequestHeader('X-Api-Key', Trim(ApiPage.Values[1]));
    Http.Send('');
    Status := Http.Status;
    if Status = 200 then
      Result := True
    else if Status = 401 then
      Err := 'The API key was not accepted.'
    else
      Err := 'The server answered HTTP ' + IntToStr(Status) + '.';
  except
    Err := GetExceptionMessage;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var Err: String;
begin
  Result := True;
  if WizardSilent then Exit;

  if CurPageID = DbPage.ID then
  begin
    if (Trim(DbPage.Values[0]) = '') or (Trim(DbPage.Values[1]) = '') then
    begin
      MsgBox('Please enter the SQL Server and the database name.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
    WizardForm.NextButton.Enabled := False;
    try
      if not TestSql(Err) then
        Result := MsgBox('Could not connect to the database:' + #13#10 + #13#10 + Err + #13#10 + #13#10 +
                         'Continue anyway? (Choose No to correct the details.)', mbConfirmation, MB_YESNO) = IDYES;
    finally
      WizardForm.NextButton.Enabled := True;
    end;
  end
  else if CurPageID = ApiPage.ID then
  begin
    if (Trim(ApiPage.Values[0]) = '') or (Trim(ApiPage.Values[1]) = '') then
    begin
      MsgBox('Please enter the API address and the API key.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
    WizardForm.NextButton.Enabled := False;
    try
      if not TestApi(Err) then
        Result := MsgBox('Could not verify the API key:' + #13#10 + #13#10 + Err + #13#10 + #13#10 +
                         'Continue anyway? (Choose No to correct it.)', mbConfirmation, MB_YESNO) = IDYES;
    finally
      WizardForm.NextButton.Enabled := True;
    end;
  end;
end;

procedure WriteConfig();
var Cs, Key, Url, Xml: String; Lines: TArrayOfString;
begin
  Cs := 'Server=' + CsVal(Trim(DbPage.Values[0])) + ';Database=' + CsVal(Trim(DbPage.Values[1])) + ';';
  if Trim(DbPage.Values[2]) = '' then
    Cs := Cs + 'Trusted_Connection=True;'
  else
    Cs := Cs + 'User ID=' + CsVal(Trim(DbPage.Values[2])) + ';Password=' + CsVal(DbPage.Values[3]) + ';';
  Cs := Cs + 'TrustServerCertificate=True;';

  Url := NormUrl(ApiPage.Values[0]);
  if Url = '' then Url := 'https://edu-care.in/api/';
  Key := Trim(ApiPage.Values[1]);
  if Key = '' then Key := 'PASTE-YOUR-KEY-HERE';

  Xml :=
    '<?xml version="1.0" encoding="utf-8"?>' + #13#10 +
    '<configuration>' + #13#10 +
    '  <connectionStrings>' + #13#10 +
    '    <!-- Legacy (old school software) SQL Server database. Written by setup; run setup with /RECONFIGURE to change. -->' + #13#10 +
    '    <add name="LegacyDb" connectionString="' + XmlEsc(Cs) + '" providerName="System.Data.SqlClient" />' + #13#10 +
    '  </connectionStrings>' + #13#10 +
    '  <appSettings>' + #13#10 +
    '    <add key="ApiBaseUrl" value="' + XmlEsc(Url) + '" />' + #13#10 +
    '    <add key="ApiKey" value="' + XmlEsc(Key) + '" />' + #13#10 +
    '    <add key="ReceiptBatchSize" value="' + XmlEsc(ReceiptBatch) + '" />' + #13#10 +
    '    <add key="StudentBatchSize" value="' + XmlEsc(StudentBatch) + '" />' + #13#10 +
    '  </appSettings>' + #13#10 +
    '  <startup>' + #13#10 +
    '    <supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8" />' + #13#10 +
    '  </startup>' + #13#10 +
    '</configuration>';

  SetArrayLength(Lines, 1);
  Lines[0] := Xml;
  if not SaveStringsToUTF8File(ConfigPath, Lines, False) then
    SuppressibleMsgBox('Could not save the settings to ' + ConfigPath, mbError, MB_OK, IDOK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { The config file is not in [Files], so at this point it exists only if this is an upgrade. }
  { A silent /RECONFIGURE shows no pages, so there is nothing new to write - keep the file. }
  if (CurStep = ssPostInstall) and ((Reconfigure and not WizardSilent) or not FileExists(ConfigPath)) then
    WriteConfig();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and FileExists(ConfigPath) and not UninstallSilent then
    if MsgBox('Also delete the saved settings (database login and API key)?' + #13#10 + #13#10 +
              'Choose No to keep them, so a later reinstall does not ask again.', mbConfirmation, MB_YESNO) = IDYES then
    begin
      DeleteFile(ConfigPath);
      RemoveDir(ExpandConstant('{app}'));
    end;
end;
