package com.ascentschools.mobile.wakeup

import androidx.core.content.FileProvider

/**
 * Own subclass so it can sit next to the Easebuzz SDK's FileProvider in the merged manifest
 * (two <provider> entries can't share the androidx.core.content.FileProvider class name).
 * Android 7-9 only: shares the downloaded wake-up sound with the system notification player.
 */
class WakeupFileProvider : FileProvider(com.ascentschools.mobile.R.xml.wakeup_paths)
