<p align="center">
  <img src="../assets/winscreen.png" width="96" alt="WinScreen 圖示">
</p>

<h1 align="center">WinScreen</h1>

<p align="center">
  <img src="https://img.shields.io/badge/status-stable-brightgreen" alt="狀態：穩定版">
  <a href="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml"><img src="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml/badge.svg" alt="建置"></a>
  <a href="https://github.com/DarkLian/WinScreen/releases"><img src="https://img.shields.io/github/v/release/DarkLian/WinScreen?label=release" alt="最新版本"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6" alt="Windows 10 與 11">
  <img src="https://img.shields.io/badge/arch-x64-4c8bf5" alt="x64">
  <a href="../../LICENSE"><img src="https://img.shields.io/github/license/DarkLian/WinScreen" alt="MIT 授權"></a>
</p>

<p align="center">
  <a href="../../README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <a href="README.ja.md">日本語</a> · <a href="README.ko.md">한국어</a> · <a href="README.de.md">Deutsch</a> · <a href="README.fr.md">Français</a> · <a href="README.es.md">Español</a> · <a href="README.pt-BR.md">Português (Brasil)</a> · <a href="README.ru.md">Русский</a> · <a href="README.uk.md">Українська</a>
</p>

## 實際效果

<p align="center">
  <a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><img src="../assets/demos/video-thumbnail.png" width="640" alt="在 YouTube 上觀看 3 分鐘示範"></a>
</p>

<p align="center"><a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><strong>在 YouTube 上觀看 3 分鐘示範</strong></a></p>

同時開啟兩個即時子母畫面：一個只裁切出影片畫面，另一個可以直接在子母畫面內捲動網頁；切換虛擬桌面時，它們也會自動跟隨。

<p align="center">
  <img src="../assets/demos/views.gif" width="880" alt="同時開啟兩個即時子母畫面：一個只裁切出影片畫面，另一個可以直接在子母畫面內捲動網頁；切換虛擬桌面時，它們也會自動跟隨。">
</p>

隨時凍結畫面、在旁邊保留凍結副本、錄製片段，或遮蓋敏感區域。

<p align="center">
  <img src="../assets/demos/picture-tools.gif" width="880" alt="隨時凍結畫面、在旁邊保留凍結副本、錄製片段，或遮蓋敏感區域。">
</p>

為任意應用程式加上圖片或影片背景，並支援自動輪播。影片支援原聲播放，每個背景都能單獨調整播放速度與亮度。

<p align="center">
  <img src="../assets/demos/backgrounds.gif" width="880" alt="為任意應用程式加上圖片或影片背景，並支援自動輪播。影片支援原聲播放，每個背景都能單獨調整播放速度與亮度。">
</p>

玻璃效果僅淡化視窗背景。調整透明強度、文字顏色與陰影，效果即時可見。

<p align="center">
  <img src="../assets/demos/glass-setup.gif" width="880" alt="玻璃效果僅淡化視窗背景。調整透明強度、文字顏色與陰影，效果即時可見。">
</p>

開啟深色模式或玻璃效果時，照片與影片依然能保持原本色彩。

<p align="center">
  <img src="../assets/demos/keep-areas.gif" width="880" alt="開啟深色模式或玻璃效果時，照片與影片依然能保持原本色彩。">
</p>

在任意虛擬桌面點選浮動錨點，即可一鍵喚回對應視窗。滑鼠停留可即時預覽視窗，還能直接把檔案拖到浮動錨點上投遞進視窗。

<p align="center">
  <img src="../assets/demos/anchors.gif" width="880" alt="在任意虛擬桌面點選浮動錨點，即可一鍵喚回對應視窗。滑鼠停留可即時預覽視窗，還能直接把檔案拖到浮動錨點上投遞進視窗。">
</p>

視窗標題列工具列：一鍵置頂、貼齊角落、調整半透明或開啟滑鼠穿透，按住 Alt 拖曳即可隨手移動視窗。

<p align="center">
  <img src="../assets/demos/toolbar.gif" width="880" alt="視窗標題列工具列：一鍵置頂、貼齊角落、調整半透明或開啟滑鼠穿透，按住 Alt 拖曳即可隨手移動視窗。">
</p>

## 在小子母畫面裡直接操作應用程式

選取視窗後按下 **Ctrl+Alt+P**，即可開啟一個始終置頂的迷你即時子母畫面。在子母畫面選單中開啟**互動**後，就能直接在子母畫面裡操作原應用程式——點選、輸入、捲動、選取文字、開啟選單全都不在話下。在 Chrome、Edge、Brave、Vivaldi、Firefox、Electron 應用程式和檔案總管中效果最佳，其他大多數應用程式也能使用。原視窗會自動隱藏在背景不佔空間，讓你邊工作邊在螢幕角落隨時看影片、回訊息或查資料。

**增強停留**可在瀏覽器及 VS Code、Discord 等應用程式中保留完整的滑鼠停留效果。對於遊戲這類不太適合在子母畫面內直接操作的應用程式，也可以設為點選子母畫面時切回原視窗，切走後再自動隱藏。詳細支援清單請見[功能相容性](../FEATURE_COMPATIBILITY.md)（英文）。

## 幫任意應用程式換上圖片或影片背景

為視窗開啟玻璃模式（**Ctrl+Alt+G**），即可在文字底層顯示靜態圖片、GIF 動圖或動態影片。在 **設定 → 效果** 中，你可以設定全域通用背景，也能為單一應用程式單獨客製。影片支援同步播放聲音，並在視窗最小化或切到其他桌面時自動暫停；支援多素材輪播，也可以直接填入網頁連結載入線上圖片或影片。

## 功能一覽

**視窗增強**
- 置頂，支援自訂彩色邊框
- 視窗半透明：可設預設不透明度、游標處按 Ctrl+Alt+滾輪微調，滑鼠停留時自動恢復不透明
- 滑鼠穿透
- 無邊框、填滿顯示器、深色標題列
- 依視窗標題或類別記住程式配置，支援僅生效一次或每次回到前景自動套用

**子母畫面**
- 支援擷取單一視窗、整個顯示器或自訂螢幕區域作為即時子母畫面
- 支援裁切、縮放、自由調整大小、預設尺寸、預設組合及已儲存的來源
- 支援 90° 旋轉或水平/垂直翻轉子母畫面，且翻轉後依然可以正常互動
- 隱藏原視窗的同時保持子母畫面即時更新
- 直接在子母畫面中一鍵將原程式靜音
- 凍結畫面、擷取或複製文字、保留凍結副本、錄製影片，以及遮蓋敏感部分
- 獨立調整子母畫面的亮度、對比和深色模式，不影響原視窗顯示
- 畫面變化通知：畫面發生變化或停止更新時自動通知
- 顯示多個區域：將同一視窗的多個局部並排顯示在同一個子母畫面裡
- 回放快取：常駐保留最近 30 秒（最長 10 分鐘）畫面，精彩瞬間隨時儲存
- 隱私防錄影：在螢幕分享和螢幕擷取畫面中隱藏任意子母畫面，或按需允許螢幕擷取子母畫面顯示
- 雙向拖放：將檔案、圖片或文字拖入子母畫面即可傳給原應用程式，也可從子母畫面直接拖出檔案或連結
- 透過子母畫面使用應用程式：支援 Chrome、Edge、Brave、Vivaldi、Firefox、Electron 應用程式、檔案總管以及大多數其他應用程式，並提供增強停留和中鍵捲動
- 每個子母畫面均可獨立設定影格率上限、不透明度、鎖定位置和滑鼠穿透
- 最小化子母畫面到工作列、停留預覽以及閱讀放大鏡
- 自動避開：子母畫面可自動避開螢幕上的文字和影像

**浮動錨點**
- 桌面懸浮按鈕，按一下即可一鍵喚回對應視窗
- 支援拖放檔案直達原視窗，滑鼠停留即可即時預覽
- 視窗被完全遮蔽時自動出現，重新可見時自動移除
- 將視窗直接最小化為浮動錨點
- 可將已新增浮動錨點的視窗從工作列移除，或一鍵暫時隱藏所有浮動錨點
- 支援在所有虛擬桌面上顯示，或僅保留在原視窗所在的桌面

**排列視窗**
- 螢幕九宮格定位、快速移至下一台顯示器、精確位置與大小設定、一鍵回到之前的位置
- 按住 Alt 或 Win 拖曳即可隨時移動和調整視窗大小，並支援邊緣貼齊
- 視窗捲起到標題列、一鍵移至最下層

**效果**
- 適用於任何應用程式的深色模式，完整保留原有色相
- 自由調整深色模式下的頁面亮度、文字亮度和保留顏色比例（支援全域或依應用程式單獨設定）
- 玻璃效果：僅淡化視窗背景，不影響前景內容
- 支援依應用程式或單一視窗獨立調整玻璃強度
- 玻璃模式支援切換淺色或深色文字，並可微調文字陰影的濃度和寬度
- 選擇要保留的區域：將視窗中的影片或圖片區域排除在玻璃和深色模式之外，且隨頁面捲動自動跟隨
- 裁切視窗（支援點選選定局部並在縮放視窗時保持裁切比例），或縮小為即時小圖塊

**背景**
- 配合玻璃效果，在視窗文字底層呈現圖片、GIF 動圖或影片
- 支援所有應用程式共用一個背景，也可為單一應用程式客製專屬背景或單獨關閉
- 多圖/多影片自動輪播，每一項都可單獨設定顯示方式、聲音、速度、亮度和獨立玻璃強度
- 支援直接透過網頁連結載入圖片與影片
- 填滿、符合、延展、並排、置中五種縮放模式
- 大尺寸預覽區：點選瀏覽檔案，或直接將檔案拖入即可生效
- 獨立影片音量控制，僅在最近使用的目標視窗位於最前面時播放聲音
- 智慧暫停：當視窗最小化、位於其他虛擬桌面或被遊戲或全螢幕應用程式遮蔽時自動暫停影片，也可設為在 Windows 省電時暫停

**日常使用**
- 標題列工具列、Ctrl+右鍵視窗選單以及完整的系統匣選單
- 支援自訂全部快捷鍵，並提供可搜尋的全部操作清單
- 提供命令列介面（CLI），方便撰寫自動化指令碼
- 設定介面與選單全面支援純鍵盤操作
- 原生 Windows 11 風格設定介面，自適應淺色與深色主題
- 忽略/生效程式清單：可排除指定程式，或設定僅對選定程式生效
- 可設為在遊戲及全螢幕應用程式執行時自動暫停，不打擾使用
- 需要時以系統管理員身分執行，輕鬆接管工作管理員等高權限視窗
- 按下 Ctrl+Alt+R 一鍵還原所有視窗；即便 WinScreen 意外停止，所有視窗也會自動恢復正常
- 支援自動更新，設定檔可輕鬆匯出並移轉到另一台電腦
- 內建介面語言：English、简体中文、繁體中文

## 安裝

可以直接從 [Microsoft Store](https://apps.microsoft.com/detail/9phn2rwh95rg) 安裝（商店中的名稱為 **Win Screen**），之後由 Microsoft Store 自動更新。也可以使用安裝程式：

前往 [Releases](https://github.com/DarkLian/WinScreen/releases) 下載 **WinScreen-…-x64-Setup.exe** 並直接執行即可。支援 64 位元 Intel / AMD（x64）處理器上的 Windows 10（2004 及更新版本）和 Windows 11。其他環境支援情況及各功能限制詳見[功能相容性](../FEATURE_COMPATIBILITY.md)（英文）。

無需安裝額外執行階段，也不需要系統管理員權限。啟動後，WinScreen 會在系統匣中安靜運作。

由於安裝程式目前尚未進行程式碼簽署，Windows SmartScreen 可能會跳出安全提示，點選**其他資訊** → **仍要執行**即可繼續。如需解除安裝，請在 Windows 的**設定 → 應用程式 → 已安裝的應用程式**中移除。

如果你使用 [Scoop](https://scoop.sh)，只需兩行命令即可安裝可攜版（後續更新由 Scoop 自動管理）：

```
scoop bucket add winscreen https://github.com/DarkLian/WinScreen
scoop install winscreen
```

## 快速上手

1. 點選你想要調整的視窗。
2. 按 **Ctrl+Alt+T** 置頂視窗，按 **Ctrl+Alt+P** 開啟即時子母畫面，或按 **Ctrl+Alt+A** 新增浮動錨點。
3. 左鍵點選系統匣圖示開啟設定，右鍵點選查看全部功能選單。
4. 隨時按 **Ctrl+Alt+R**，即可將所有視窗恢復如初。

| 操作 | 快捷鍵 |
| --- | --- |
| 置頂或取消置頂 | Ctrl+Alt+T |
| 開啟或關閉即時子母畫面 | Ctrl+Alt+P |
| 新增或移除浮動錨點 | Ctrl+Alt+A |
| 更不透明 / 更透明 | Ctrl+Alt+Up / Down |
| 開關預設不透明度 | Ctrl+Alt+O |
| 開關滑鼠穿透 | Ctrl+Alt+C |
| 開關深色模式 | Ctrl+Alt+D |
| 開關玻璃模式 | Ctrl+Alt+G |
| 縮小為即時小圖塊 | Ctrl+Alt+W |
| 裁切或取消裁切 | Ctrl+Alt+X |
| 記住或忘記此程式的配置 | Ctrl+Alt+Shift+S |
| 還原此視窗 | Ctrl+Alt+U |
| 還原所有視窗 | Ctrl+Alt+R |
| 查看你的快捷鍵 | 按住 Ctrl+Alt |

完整功能說明請查閱 **[使用指南](USER_GUIDE.zh-TW.md)**。

## 常見問題

### 軟體穩定可靠嗎？

WinScreen 源自個人熱情，最初是為了解決我自己在日常使用 Windows 時遇到的痛點，開發過程中也大量借助了 AI 程式設計代理的協助——這一點我更願意坦誠說明。

我能保證的是認真把好每一關：所有變更都會在 Windows 10 和 Windows 11 上實測，收到 Bug 回報也會及時排查修復，不會置之不理。但單靠我一個人很難涵蓋所有的 Windows 版本、硬體環境和第三方軟體。這正是社群回饋最寶貴的地方：如果你遇到任何異常，歡迎隨時[提交 Issue](https://github.com/DarkLian/WinScreen/issues)。

### 為什麼不直接用 PowerToys？

PowerToys 是一套非常出色的通用 Windows 效率工具集，而 WinScreen 專注的是另一類場景：互動式子母畫面、應用程式動態背景、浮動錨點以及更深度的視窗自訂。

WinScreen 旨在補足 Windows 效率工具生態，而不是取代 PowerToys；同時這些功能的實作複雜度也過高，並不適合以 PR 的形式合併進 PowerToys。

### WinScreen 和 WindowTop 有什麼不同？

WindowTop 是 WinScreen 的重要靈感來源。兩者最大的區別在於：WindowTop 是閉源付費軟體，而 WinScreen 基於 MIT 授權完全免費且開源。

此外，WinScreen 也在不斷打磨自己的特色功能，尤其是互動式子母畫面、動態應用程式背景以及更順手的視窗工作流程。

### 這個專案會長期維護嗎？

WinScreen 是一個憑熱愛驅動的非營利開源專案。我計畫持續打磨和迭代它，社群的測試、問題回報和程式碼貢獻都是推動專案前進的重要動力。

同時，得益於 MIT 授權，任何人都可以隨時 Fork 本專案並繼續開發。

### 安全嗎？

WinScreen 100% 開源，任何人都可以檢視原始碼、核對每一次提交，或自行從原始碼建置。

軟體不收集也不上傳任何個人隱私資料。連網行為僅限於檢查更新，以及在你主動填寫網頁連結時下載對應的背景圖片或影片。本機診斷記錄只會保存在你的電腦上，除非你主動分享，否則絕不會上傳。

## 更新

你可以在 **設定 → 一般 → 版本更新** 中自由選擇發現新版本時的處理方式：關閉（預設）、有新版本時通知我，或在關閉 WinScreen 時自動為你安裝。可攜版不支援自動更新，偵測到新版本時會跳出通知並為你開啟下載頁面。若需手動更新，只需先結束 WinScreen，再執行新版安裝程式即可，原有設定會自動保留。

## 回饋與支持

WinScreen 由 DarkLian 在 AI 助手的協助下開發維護。你能給予的最大幫助，就是告訴我們它的實際使用體驗。無論是新點子、Bug 回報，還是哪怕一點點不順手的細節，都歡迎[提交 Issue](https://github.com/DarkLian/WinScreen/issues)。想了解什麼樣的回饋最有幫助，可以看看 **[參與貢獻](../../CONTRIBUTING.md)**（英文）。

如果 WinScreen 確實幫到了你，也可以在 [Ko-fi](https://ko-fi.com/darklian) 上請作者喝杯咖啡。

## 自行建置

建置需要 `global.json` 中指定版本的 .NET 10 SDK（如需一併建置可選的增強停留輔助元件，還需安裝 MSVC C++ 建置工具，或透過 `WINSCREEN_ZIG` 指定 Zig）。執行 `.\build.ps1 -SkipInteractive`，產生的安裝程式會輸出到 `dist\local` 目錄。

若想了解各功能在不同類型視窗上的具體表現及原始碼中的判定邏輯，請參閱[功能相容性](../FEATURE_COMPATIBILITY.md)（英文）。

## 程式碼簽署政策

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

WinScreen 已提出免費程式碼簽署申請，目前仍在等待核准：SignPath Foundation 希望專案先累積更多使用者。在此之前，發布版本均保持未簽署狀態。獲准後，安裝程式及 WinScreen 自身的程式檔案將由 GitHub Actions 直接從本儲存庫建置，且僅在 SignPath 後台經人工核准後才會執行簽署。

- **提交者與審查者：**[DarkLian](https://github.com/DarkLian) 在 AI 助手的協助下負責 WinScreen 的程式碼撰寫與審查。所有外部貢獻均須經 DarkLian 審核後方可合併，其他人無權修改程式碼或發布版本。
- **核准者：**[DarkLian](https://github.com/DarkLian) 負責逐一核准每次簽署請求與版本發布。
- **隱私承諾：**WinScreen 絕不會向外部傳送任何關於你或你電腦的資訊。僅在你開啟更新通知、自動更新或手動點選**檢查更新**時才會連網，且只向 GitHub 查詢最新版本號（參見 [GitHub 隱私權聲明](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)）。當你為玻璃背景指定網頁連結時，程式會直接向該位址拉取素材，目標網站看到的僅是與一般瀏覽器一致的存取請求。本機保留的簡短排查記錄絕不會離開你的電腦，除非你主動傳送。

## 授權

[MIT](../../LICENSE)
