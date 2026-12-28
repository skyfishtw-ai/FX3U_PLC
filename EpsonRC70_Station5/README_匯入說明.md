# Station 5 (C4 六軸機械手臂) — Epson RC+ 7.0 模擬器與 C# 數位孿生整合專案

## 專案路徑
- **Epson RC+ 7.0 預設專案目錄**：`C:\EpsonRC70\Projects\Station5_C4\`
- **工作區同步備份**：`EpsonRC70_Station5\`

## 內含檔案
- `Station5_C4.sprj`：Epson RC+ 7.0 專案檔（使用 **C4** 六軸機械手臂 / `C4 Sample` 虛擬控制器）
- `Main.prg`：SPEL+ 主程式（含 `main`、`FeedRed`、`FeedSilver`、`FeedBlue`、`PickAndPlace`），使用工具座標 `-TLZ(50)` 進行安全上下料，並透過 TCP Port `18400` 通知 C# 數位孿生
- `Points.pts`：C4 專用 `ENVT0100` 點位檔（`P0` `P_Home`、`P1` `P_Pick_Red`、`P2` `P_Pick_Silver`、`P3` `P_Pick_Blue`、`P4` `P_Infeed_Chute`）
- `station5_weight_sorting.step`：第五題重量判別與整列站 3D CAD（STEP 格式，來源：`C:\Test_AI\gembridge\freecad_models\station5_weight_sorting.step`）
- `station5_weight_sorting.stl`：第五題 3D CAD（STL 備用格式）

## 操作步驟
1. **開啟專案**：在 Epson RC+ 7.0 點選 **專案 → 開啟專案**，選擇 `Projects\Station5_C4`。
2. **切換為虛擬控制器（C4）**：將工具列「**連接：**」從「離線」切換為 **`C4 Sample`**（Virtual）。
3. **開啟 3D 模擬器並匯入 CAD**：
   - 點選工具列 **Simulator** 圖示（或 **工具 → Simulator**）。
   - 於 Simulator 的 **物件清單（Objects）** 新增 **CAD**，選擇專案內的 `station5_weight_sorting.step`（或 `.stl`）即可顯示 3D 環境。
4. **連動 C# 數位孿生**：
   - 先啟動 `Fx3uPlcMonitor.exe` 並以「離線模擬」模式連線（會自動啟動 TCP Bridge Port **`18400`**）。
   - 在 Epson RC+ 7.0 執行 `Main.prg`（按 `F5` 或 **Run**）：
     - 抓取紅色圓形放到入料倉 → 送出 `FEED:RED` → C# 數位孿生自動投入 `RoundAluminum` 並觸發 `ST/RST (X16)` 繼續分揀。
     - 抓取銀色金屬放到入料倉 → 送出 `FEED:SILVER` → C# 數位孿生自動投入 `SquareAluminum` 並繼續分揀。
     - 抓取藍色塑膠放到入料倉 → 送出 `FEED:BLUE` → C# 數位孿生自動投入 `SquarePlastic` 並繼續分揀。
   - 若 C# 端未啟動，Epson RC+ 7.0 仍會在 Simulator 中獨立完成取放料動作。
