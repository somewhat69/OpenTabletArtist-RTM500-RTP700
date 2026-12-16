package io.github.opentabletartist.android.backend;

interface IUhidService {
    String startVirtualDevice(int maxX, int maxY, int maxPressure, int screenWidth, int screenHeight, int backendPreference);
    void sendStylusReport(int x, int y, int pressure, int tiltX, int tiltY, boolean inRange, boolean tipDown, boolean btn1, boolean btn2);
    void sendMouseReport(int buttonMask, int dx, int dy, int wheelDelta);
    void sendKeyboardReport(int modifiers, int hidKeyCode);
    void destroyDevice();
    boolean isDeviceActive();
    String getBackendInfo();
    String runKernelDiagnostics();
}
