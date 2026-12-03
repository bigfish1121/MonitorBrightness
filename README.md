# MonitorBrightness 螢幕亮度調整工具

在 Windows 上直接用滑桿調整**外接螢幕**和**筆電內建螢幕**的亮度，不用再按螢幕上的實體按鈕。

程式常駐在右下角系統匣，點一下太陽圖示就能調整。

## 功能

- 外接螢幕透過 **DDC/CI** 調整亮度（與螢幕按鈕使用相同的控制訊號）
- 筆電內建螢幕透過 Windows WMI 調整
- 多螢幕各自一條滑桿，另有 0% / 25% / 50% / 75% / 100% 一鍵同步調整
- 常駐系統匣，點視窗外或按 Esc 自動收起
- 插拔螢幕、睡眠喚醒後自動重新偵測
- 可設定開機自動啟動
- 單一 exe、免安裝，只使用 Windows 內建的 .NET Framework 4.x

## 使用方式

1. 到 [Releases](../../releases) 下載 `MonitorBrightness.exe`，放在固定的資料夾
2. 雙擊執行，右下角會出現太陽圖示
3. 左鍵點圖示：開啟／關閉調整視窗
4. 右鍵點圖示：重新偵測螢幕、開機時自動啟動、結束程式

> 第一次執行若出現「Windows 已保護您的電腦」，請按「其他資訊」→「仍要執行」。這是因為程式沒有數位簽章，也可以改用下方方式自行編譯。

## 外接螢幕抓不到？

- 在螢幕的 OSD 選單中開啟 **DDC/CI**（部分螢幕預設關閉）
- 使用 HDMI / DisplayPort / USB-C 直接連接；部分擴充座、DisplayLink 轉接器、MST 菊鏈不支援 DDC/CI
- 調整後在系統匣圖示按右鍵 →「重新偵測螢幕」

## 自行編譯

不需安裝 Visual Studio，Windows 內建的 C# 編譯器即可：

雙擊 `build.bat`，或在命令列執行：

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /win32icon:app.ico /r:System.Management.dll /out:MonitorBrightness.exe MonitorBrightness.cs
```

## 系統需求

- Windows 10 / 11
- 支援 DDC/CI 的外接螢幕

## 授權

[MIT License](LICENSE)
