using System.Globalization;
using System.Text;

namespace Fx3uPlcMonitor.Communication;

/// <summary>
/// 三菱 PLC FX3U 程式埠（Programming Port）通訊協定編解碼與校驗和工具類別。
/// </summary>
public static class Fx3uProtocol
{
    public const byte Stx = 0x02;
    public const byte Etx = 0x03;
    public const byte Ack = 0x06;
    public const byte Nak = 0x15;

    /// <summary>
    /// 單組 X 或 Y 監控的接點總數（X0~X7、X10~X17 各 16 點；Y0~Y7、Y10~Y17 各 16 點）。
    /// </summary>
    public const int PointCount = 16;

    /// <summary>
    /// 回傳資料封包固定長度：STX(1) + 4 ASCII Hex(4) + ETX(1) + Checksum(2) = 8 Bytes。
    /// </summary>
    public const int ReadResponseLength = 8;

    private static readonly byte[] ReadY0ToY17Body = "000A002"u8.ToArray();
    private static readonly byte[] ReadX0ToX17Body = "0008002"u8.ToArray();

    /// <summary>
    /// 依據 0~15 的線性索引回傳八進位接點名稱（例如 0 -> Y0, 7 -> Y7, 8 -> Y10, 15 -> Y17）。
    /// </summary>
    public static string GetPointName(string prefix, int pointIndex)
    {
        if (pointIndex is < 0 or >= PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pointIndex), pointIndex, "接點索引必須介於 0 到 15 之間。");
        }

        int octalNumber = pointIndex < 8 ? pointIndex : pointIndex + 2;
        return $"{prefix}{octalNumber}";
    }

    /// <summary>
    /// 計算三菱 FX 通訊協定 Checksum：將 STX 之後至 ETX（含 ETX）的所有位元組加總，取低位元組轉為 2 碼大寫十六進位 ASCII。
    /// </summary>
    public static (byte HighAscii, byte LowAscii) ComputeChecksum(ReadOnlySpan<byte> payloadThroughEtx)
    {
        int sum = 0;
        foreach (byte b in payloadThroughEtx)
        {
            sum += b;
        }

        byte lowByte = (byte)(sum & 0xFF);
        string hex = lowByte.ToString("X2", CultureInfo.InvariantCulture);
        return ((byte)hex[0], (byte)hex[1]);
    }

    /// <summary>
    /// 封裝標準 FX 框架：[STX] + body + [ETX] + [CS1][CS2]。
    /// </summary>
    public static byte[] BuildFrame(ReadOnlySpan<byte> body)
    {
        byte[] frame = new byte[1 + body.Length + 1 + 2];
        frame[0] = Stx;
        body.CopyTo(frame.AsSpan(1));
        frame[1 + body.Length] = Etx;

        // Checksum 計算範圍不含 STX，包含 body 與 ETX
        var (csHigh, csLow) = ComputeChecksum(frame.AsSpan(1, body.Length + 1));
        frame[^2] = csHigh;
        frame[^1] = csLow;
        return frame;
    }

    /// <summary>
    /// 建立讀取 Y0~Y17 指令：02 30 30 30 41 30 30 32 03 36 36。
    /// </summary>
    public static byte[] BuildReadY0ToY17Command() => BuildFrame(ReadY0ToY17Body);

    /// <summary>
    /// 建立讀取 X0~X17 指令：02 30 30 30 38 30 30 32 03 35 44。
    /// </summary>
    public static byte[] BuildReadX0ToX17Command() => BuildFrame(ReadX0ToX17Body);

    /// <summary>
    /// 建立強制 Y 接點 ON/OFF 指令（pointIndex: 0~7 對應 Y0~Y7，8~15 對應 Y10~Y17）。
    /// </summary>
    public static byte[] BuildForceYCommand(int pointIndex, bool turnOn)
    {
        if (pointIndex is < 0 or >= PointCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pointIndex), pointIndex, "Y 接點索引必須介於 0 到 15 之間。");
        }

        char cmd = turnOn ? '7' : '8';
        string bodyText = $"{cmd}{pointIndex:X2}05";
        return BuildFrame(Encoding.ASCII.GetBytes(bodyText));
    }

    /// <summary>
    /// 解析讀取 X0~X17 或 Y0~Y17 之 PLC 回傳封包（8 Bytes），回傳長度 16 的布林陣列。
    /// 陣列索引 0~7 對應 0~7，索引 8~15 對應 10~17。
    /// </summary>
    public static bool[] ParseBitStatesResponse(ReadOnlySpan<byte> frame, bool verifyChecksum = true)
    {
        if (frame.Length != ReadResponseLength)
        {
            throw new InvalidDataException($"PLC 回傳長度錯誤：預期 {ReadResponseLength} bytes，實際 {frame.Length} bytes。");
        }

        if (frame[0] != Stx || frame[5] != Etx)
        {
            throw new InvalidDataException($"PLC 回傳框架格式錯誤（STX/ETX 不符）：{FormatHex(frame)}");
        }

        if (verifyChecksum)
        {
            var (expectedHigh, expectedLow) = ComputeChecksum(frame[1..6]);
            if (frame[6] != expectedHigh || frame[7] != expectedLow)
            {
                string expected = $"{(char)expectedHigh}{(char)expectedLow}";
                string actual = $"{(char)frame[6]}{(char)frame[7]}";
                throw new InvalidDataException($"PLC 回傳 Checksum 驗證失敗：預期 {expected}，實際 {actual}。");
            }
        }

        int nibble0 = ParseHexNibble(frame[1]); // D0 -> bit 4~7 (Y4~Y7 / X4~X7)
        int nibble1 = ParseHexNibble(frame[2]); // D1 -> bit 0~3 (Y0~Y3 / X0~X3)
        int nibble2 = ParseHexNibble(frame[3]); // D2 -> bit 12~15 (Y14~Y17 / X14~X17)
        int nibble3 = ParseHexNibble(frame[4]); // D3 -> bit 8~11 (Y10~Y13 / X10~X13)

        bool[] states = new bool[PointCount];
        FillNibbleBits(states, offset: 4, nibble0);
        FillNibbleBits(states, offset: 0, nibble1);
        FillNibbleBits(states, offset: 12, nibble2);
        FillNibbleBits(states, offset: 8, nibble3);
        return states;
    }

    private static void FillNibbleBits(bool[] target, int offset, int nibble)
    {
        for (int bit = 0; bit < 4; bit++)
        {
            target[offset + bit] = (nibble & (1 << bit)) != 0;
        }
    }

    private static int ParseHexNibble(byte asciiByte)
    {
        return asciiByte switch
        {
            >= (byte)'0' and <= (byte)'9' => asciiByte - '0',
            >= (byte)'A' and <= (byte)'F' => asciiByte - 'A' + 10,
            >= (byte)'a' and <= (byte)'f' => asciiByte - 'a' + 10,
            _ => throw new InvalidDataException($"回傳資料包含非十六進位 ASCII 字元：0x{asciiByte:X2}")
        };
    }

    /// <summary>
    /// 將位元組資料轉為大寫十六進位空白分隔字串，供通訊記錄與除錯使用。
    /// </summary>
    public static string FormatHex(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(data.Length * 3 - 1);
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(data[i].ToString("X2", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }
}
