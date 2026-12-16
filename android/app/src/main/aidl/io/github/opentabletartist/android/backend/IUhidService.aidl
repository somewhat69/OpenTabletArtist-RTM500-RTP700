package io.github.opentabletartist.android.backend;

interface IUhidService {
    boolean createDevice(int maxX, int maxY, int maxPressure);
    void sendStylusReport(int x, int y, int pressure, int tiltX, int tiltY, boolean inRange, boolean tipDown, boolean btn1, boolean btn2);
    void sendMouseReport(int buttonMask, int dx, int dy, int wheelDelta);
    void sendKeyboardReport(int modifiers, int hidKeyCode);
    void destroyDevice();
    boolean isDeviceActive();
}
