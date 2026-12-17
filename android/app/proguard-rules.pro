# Keep AIDL Shizuku user service & standalone app_process daemon classes intact
-keep class io.github.opentabletartist.android.backend.IUhidService { *; }
-keep class io.github.opentabletartist.android.backend.IUhidService$Stub { *; }
-keep class io.github.opentabletartist.android.backend.UhidUserService { *; }
-keep class io.github.opentabletartist.android.backend.StandaloneDaemonMain { *; }
