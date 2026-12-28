namespace Fx3uPlcMonitor.Station5;

public readonly record struct SourceHighlightRange(
    string FileLabel,
    int StartLine,
    int EndLine,
    string Description);

/// <summary>
/// 載入真實 C# (Q2StateMachine.cs) 與 JavaScript (twin.js) 原始碼，並依目前 Q2Phase 計算執行中的反白行號範圍。
/// </summary>
public sealed class SourceCodeTracker
{
    public string[] CSharpLines { get; }
    public string[] JavaScriptLines { get; }

    public SourceCodeTracker()
    {
        CSharpLines = LoadSourceLines(
            Path.Combine(AppContext.BaseDirectory, "SourceView", "Q2StateMachine.cs"),
            Path.Combine("src", "Fx3uPlcMonitor", "Station5", "Q2StateMachine.cs"));

        JavaScriptLines = LoadSourceLines(
            Path.Combine(AppContext.BaseDirectory, "wwwroot", "twin.js"),
            Path.Combine("src", "Fx3uPlcMonitor", "wwwroot", "twin.js"));
    }

    public SourceHighlightRange GetCSharpHighlight(Q2Phase phase)
    {
        if (CSharpLines.Length == 0)
        {
            return new SourceHighlightRange("Q2StateMachine.cs", 1, 1, "找不到原始碼檔案");
        }

        return phase switch
        {
            Q2Phase.Step22_EmergencyStop => FindBlockByMarker(
                "Q2StateMachine.cs",
                CSharpLines,
                "if (IsEmergencyActive)",
                "return commands;",
                "急停互鎖切斷輸出"),

            Q2Phase.ManualMode => FindBlockByMarker(
                "Q2StateMachine.cs",
                CSharpLines,
                "public Station5CommandResult RequestManualOutput(",
                "return new Station5CommandResult(true, LastStatusMessage, commands);",
                "手動單動互鎖與雙線圈互斥"),

            _ => FindSwitchCaseBlock("Q2StateMachine.cs", CSharpLines, $"case Q2Phase.{phase}:", $"執行 {phase}")
        };
    }

    public SourceHighlightRange GetJavaScriptHighlight(Q2Phase phase)
    {
        if (JavaScriptLines.Length == 0)
        {
            return new SourceHighlightRange("twin.js", 1, 1, "找不到原始碼檔案");
        }

        return phase switch
        {
            Q2Phase.Step2_TopDownAndClassify or Q2Phase.Step3_TopUp => FindBlockByMarker(
                "twin.js", JavaScriptLines, "// 2. 頂料缸 A", "// 3. 水平滑座 B", "3D 頂料缸 A 同步"),

            Q2Phase.Step4_HorizExtend or Q2Phase.Step8_HorizRetract or Q2Phase.Step24_ReturnHorizBack => FindBlockByMarker(
                "twin.js", JavaScriptLines, "// 3. 水平滑座 B", "// 4. 垂直升降柱 C", "3D 水平滑座 B 同步"),

            Q2Phase.Step5_VertDownPick or Q2Phase.Step7_VertUpPick or Q2Phase.Step10_VertDownPlace or Q2Phase.Step13_VertUpPlace => FindBlockByMarker(
                "twin.js", JavaScriptLines, "// 4. 垂直升降柱 C", "// 5. 夾爪 D", "3D 垂直升降柱 C 同步"),

            Q2Phase.Step6_GripperClose or Q2Phase.Step11_GripperOpen or Q2Phase.Step23_ReturnOpenGripper => FindBlockByMarker(
                "twin.js", JavaScriptLines, "// 5. 夾爪 D", "// 6. 姿勢翻轉", "3D 夾爪 D 同步"),

            Q2Phase.Step9_TrayAdvance or Q2Phase.Step14_TrayRetract or Q2Phase.Step25_ReturnTrayHome => FindBlockByMarker(
                "twin.js", JavaScriptLines, "// 1. 整列盤位置", "// 2. 頂料缸 A", "3D 整列盤位置同步 (p0/p1/p2)"),

            Q2Phase.Step22_EmergencyStop => FindBlockByMarker(
                "twin.js", JavaScriptLines, "if (state.isEmergencyActive)", "} else {", "3D 急停警報橫幅與鎖定"),

            _ => FindBlockByMarker(
                "twin.js", JavaScriptLines, "function applyStateUpdate(state)", "updateHudFromState(state);", "3D WebSocket 狀態幀同步")
        };
    }

    private static SourceHighlightRange FindSwitchCaseBlock(string fileLabel, string[] lines, string caseMarker, string desc)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].Contains(caseMarker, StringComparison.Ordinal))
            {
                continue;
            }

            int start = i + 1;
            int end = start;
            for (int j = i + 1; j < Math.Min(lines.Length, i + 45); j++)
            {
                end = j + 1;
                if (lines[j].TrimStart().StartsWith("break;", StringComparison.Ordinal))
                {
                    break;
                }
            }

            return new SourceHighlightRange(fileLabel, start, end, desc);
        }

        return new SourceHighlightRange(fileLabel, 1, Math.Min(10, lines.Length), desc);
    }

    private static SourceHighlightRange FindBlockByMarker(
        string fileLabel,
        string[] lines,
        string startMarker,
        string endMarker,
        string desc)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].Contains(startMarker, StringComparison.Ordinal))
            {
                continue;
            }

            int start = i + 1;
            int end = Math.Min(lines.Length, start + 10);
            for (int j = i + 1; j < Math.Min(lines.Length, i + 35); j++)
            {
                if (lines[j].Contains(endMarker, StringComparison.Ordinal))
                {
                    end = j;
                    break;
                }

                end = j + 1;
            }

            return new SourceHighlightRange(fileLabel, start, Math.Max(start, end), desc);
        }

        return new SourceHighlightRange(fileLabel, 1, Math.Min(10, lines.Length), desc);
    }

    private static string[] LoadSourceLines(string primaryPath, string relativeFallback)
    {
        if (File.Exists(primaryPath))
        {
            return File.ReadAllLines(primaryPath);
        }

        string? dir = AppContext.BaseDirectory;
        for (int depth = 0; depth < 7 && !string.IsNullOrEmpty(dir); depth++)
        {
            string candidate = Path.Combine(dir, relativeFallback);
            if (File.Exists(candidate))
            {
                return File.ReadAllLines(candidate);
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return [];
    }
}
