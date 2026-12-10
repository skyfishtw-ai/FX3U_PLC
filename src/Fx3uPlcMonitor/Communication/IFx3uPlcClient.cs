namespace Fx3uPlcMonitor.Communication;

/// <summary>
/// 三菱 PLC FX3U 通訊客戶端介面，定義連線、讀取 X/Y 狀態與強制 Y 輸出操作。
/// </summary>
public interface IFx3uPlcClient : IDisposable
{
    bool IsConnected { get; }
    string PortName { get; }

    event Action<string, byte[]>? FrameTransmitted;
    event Action<string, byte[]>? FrameReceived;

    void Connect(string portName);
    void Disconnect();

    bool[] ReadY0ToY17();
    bool[] ReadX0ToX17();
    void ForceY(int pointIndex, bool turnOn);
    bool ToggleY(int pointIndex, bool currentReadState);
}
