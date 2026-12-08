<p align="center">
  <img src="docs/assets/winscreen.png" width="96" alt="WinScreen 圖示">
</p>

<h1 align="center">WinScreen</h1>

<p align="center">
  <strong>正式版。</strong>標為<em>實驗性</em>的功能仍可能變化。現在最需要你的回饋。
</p>

<p align="center">
  <img src="https://img.shields.io/badge/status-stable-brightgreen" alt="狀態：正式版">
  <a href="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml"><img src="https://github.com/DarkLian/WinScreen/actions/workflows/build.yml/badge.svg" alt="建置"></a>
  <a href="https://github.com/DarkLian/WinScreen/releases"><img src="https://img.shields.io/github/v/release/DarkLian/WinScreen?label=release" alt="最新版本"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6" alt="Windows 10 與 11">
  <img src="https://img.shields.io/badge/arch-x64-4c8bf5" alt="x64">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/DarkLian/WinScreen" alt="MIT 授權"></a>
</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <a href="README.ja.md">日本語</a> · <a href="README.ko.md">한국어</a> · <a href="README.de.md">Deutsch</a> · <a href="README.fr.md">Français</a> · <a href="README.es.md">Español</a> · <a href="README.pt-BR.md">Português (Brasil)</a> · <a href="README.ru.md">Русский</a> · <a href="README.uk.md">Українська</a>
</p>

## 實際效果

<p align="center">
  <a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><img src="docs/assets/demos/video-thumbnail.png" width="640" alt="在 YouTube 上觀看 3 分鐘示範"></a>
</p>

<p align="center"><a href="https://www.youtube.com/watch?v=e7Cy8dLCOQk"><strong>在 YouTube 上觀看 3 分鐘示範</strong></a></p>

同時開兩個檢視：一個裁切到只剩影片畫面，另一個可以直接在檢視裡捲動網頁。切換到另一個虛擬桌面，它們也跟著。

<p align="center">
  <img src="docs/assets/demos/views.gif" width="880" alt="同時開兩個檢視：一個裁切到只剩影片畫面，另一個可以直接在檢視裡捲動網頁。切換到另一個虛擬桌面，它們也跟著。">
</p>

凍結檢視、在旁邊留一份凍結的副本、錄一段影片，或遮蓋隱私部分。

<p align="center">
  <img src="docs/assets/demos/picture-tools.gif" width="880" alt="凍結檢視、在旁邊留一份凍結的副本、錄一段影片，或遮蓋隱私部分。">
</p>

任何應用程式後面都能放圖片或影片，並輪流播放。影片可以帶自己的聲音，每一個都有自己的速度和亮度。

<p align="center">
  <img src="docs/assets/demos/backgrounds.gif" width="880" alt="任何應用程式後面都能放圖片或影片，並輪流播放。影片可以帶自己的聲音，每一個都有自己的速度和亮度。">
</p>

玻璃效果只淡化頁面。淡化程度、文字和文字陰影都能調，改動馬上看得到。

<p align="center">
  <img src="docs/assets/demos/glass-setup.gif" width="880" alt="玻璃效果只淡化頁面。淡化程度、文字和文字陰影都能調，改動馬上看得到。">
</p>

在深色模式和玻璃效果下，讓相片或影片保持原樣。

<p align="center">
  <img src="docs/assets/demos/keep-areas.gif" width="880" alt="在深色模式和玻璃效果下，讓相片或影片保持原樣。">
</p>

浮動錨點點一下就把視窗帶回來，在哪個桌面都可以。指標停在錨點上就能預覽視窗，把檔案拖上去就能放進它的視窗。

<p align="center">
  <img src="docs/assets/demos/anchors.gif" width="880" alt="浮動錨點點一下就把視窗帶回來，在哪個桌面都可以。指標停在錨點上就能預覽視窗，把檔案拖上去就能放進它的視窗。">
</p>

視窗標題列上的工具列：置頂、放到角落、半透明或滑鼠穿透，按住 Alt 拖曳就能移動視窗。

<p align="center">
  <img src="docs/assets/demos/toolbar.gif" width="880" alt="視窗標題列上的工具列：置頂、放到角落、半透明或滑鼠穿透，按住 Alt 拖曳就能移動視窗。">
</p>

## 透過小檢視使用應用程式

在視窗上按 **Ctrl+Alt+P**，即可開啟一個置頂的小即時檢視。在檢視選單中開啟**互動**，就能直接在檢視裡使用應用程式：
點選、輸入、捲動、選取文字和開啟選單。Chrome、Edge、Brave、Vivaldi、Firefox、Electron 應用程式和檔案總管可直接使用，其他應用程式為（*實驗性*）。真正的視窗會隱藏起來，讓影片、聊天或文件一直待在角落，方便你邊看邊做別的事。

**增強停留**（*實驗性*）讓瀏覽器以及 VS Code、Discord 等應用程式的停留效果正常顯示。對於不適合透過檢視使用的應用程式（例如遊戲），
點選檢視可改為顯示原視窗，切換到別的視窗後它會再次隱藏。詳情請見[功能相容性](docs/FEATURE_COMPATIBILITY.md)（英文）。

## 在任何應用程式後面放圖片或影片

為視窗開啟玻璃效果（**Ctrl+Alt+G**），它的文字後面就能顯示圖片、GIF 動畫或影片。在 **設定 → 效果** 中可以為所有應用程式選一個，
也可以給某個應用程式單獨設定。影片可以播放聲音，視窗最小化或在其他桌面時會暫停。可以放多個輪流顯示，也可以用網路連結。

## 功能

**視窗**
- 置頂，可加彩色邊框
- 半透明：預設透明度、Ctrl+Alt+滾輪調整指標下的視窗、滑鼠停留時恢復不透明
- 滑鼠穿透
- 無邊框、填滿顯示器、深色標題列
- 記住程式的配置，可依標題或類別比對視窗，只用一次或每次都用

**子母畫面**
- 為視窗、整個顯示器或螢幕的一部分開啟即時檢視
- 裁切、縮放、調整大小、預設尺寸、預設組合和已儲存的來源
- 把檢視每次旋轉 90 度或翻轉，照樣可以透過它使用應用程式
- 隱藏原視窗並保持檢視更新
- 在檢視中將原程式靜音
- 凍結檢視，複製它的畫面或其中的文字，保留一份凍結的副本，錄製檢視，或遮蓋私密部分
- 調整檢視的亮度、對比或改成深色，原視窗不變
- 檢視畫面變化或停止變化時通知你
- 在一個檢視中並排顯示視窗的幾個部分
- 保留檢視最近 30 秒（最長 10 分鐘），有狀況時隨時儲存
- 讓任何檢視不出現在螢幕分享和螢幕擷取畫面中，或讓螢幕的檢視出現在其中
- 把檔案、圖片或文字拖到檢視上，放進它的應用程式；也能從檢視中拖出檔案或連結
- 透過檢視使用應用程式：Chrome、Edge、Brave、Vivaldi、Firefox、Electron 應用程式和檔案總管；其他應用程式、增強停留與中鍵捲動（*實驗性*）
- 每個檢視單獨設定影格率上限、不透明度、鎖定位置與滑鼠穿透
- 把檢視最小化到工作列、停留預覽與閱讀放大鏡
- 自動避開文字與影像的檢視

**浮動錨點**
- 浮動按鈕，點一下就把視窗帶回來
- 可把檔案拖到上面，指標停留時顯示即時預覽
- 視窗被擋住時自動新增和移除
- 把視窗最小化為浮動錨點
- 可把對應視窗從工作列移除，或暫時隱藏所有浮動錨點
- 顯示在所有虛擬桌面上，或只顯示在其視窗所在的桌面

**排列**
- 螢幕上的九個位置、下一台顯示器、精確的位置與大小、上一個位置
- 按住 Alt 或 Win 拖曳即可移動和調整大小，並可貼齊螢幕邊緣
- 捲起到標題列、移至最下層

**效果**
- 適用於任何應用程式的深色模式，保留每種顏色的色調
- 深色模式下頁面和文字的亮度，以及保留多少顏色，可為所有應用程式或每個應用程式分別設定
- 只淡化背景的玻璃效果
- 為每個應用程式或單一視窗設定玻璃的淡化程度
- 玻璃上的文字可設為淺色或深色，柔和陰影的強度和寬度都可以調整
- 為應用程式視窗標記保持原樣的區域（例如影片），玻璃和深色模式不會改變它們，且會隨頁面捲動而移動
- 裁切視窗（或點選視窗的某一部分，視窗調整大小時裁切會跟隨），或縮小成即時小圖塊

**背景**
- 透過玻璃效果，在視窗文字後面顯示圖片、GIF 動畫或影片
- 所有應用程式共用一個背景，也可以讓某些應用程式用自己的，或者不用
- 多個圖片和影片輪流顯示，每個都有自己的顯示方式、聲音、速度、亮度和玻璃程度
- 來自網路連結的圖片和影片
- 填滿、符合、延展、並排或置中
- 大預覽：按一下選擇檔案，或把檔案拖到上面
- 影片聲音有獨立的音量，只從最近使用的視窗播放，且只在該視窗位於最前面時播放
- 視窗最小化或在其他桌面、有遊戲或全螢幕應用程式在前面、或 Windows 在省電時，影片會暫停

**日常使用**
- 標題列工具列、Ctrl+右鍵視窗選單和完整的系統匣選單
- 可修改的快捷鍵，以及可搜尋的全部操作清單
- 供指令碼使用的命令列
- 只用鍵盤即可操作設定與選單
- 與 Windows 11 一致的設定介面，支援淺色與深色
- 指定不處理的程式，或只處理哪些程式
- 遊戲與全螢幕應用程式執行時自動暫停
- 需要時以系統管理員身分執行，用於工作管理員等應用程式
- 按 Ctrl+Alt+R 恢復一切；即使 WinScreen 意外停止，視窗也會恢復
- 自動更新，設定可移轉到另一台電腦
- English、简体中文與繁體中文

## 安裝

從 [Releases](https://github.com/DarkLian/WinScreen/releases) 下載 **WinScreen-…-x64-Setup.exe** 並執行。
適用於 64 位元 Intel 或 AMD 電腦（x64）上的 Windows 10（2004 版或更新版本）與 Windows 11。
其他系統的情況以及各功能能做什麼、不能做什麼，請見[功能相容性](docs/FEATURE_COMPATIBILITY.md)（英文）。

不用另外安裝任何東西，也無須系統管理員權限即可執行。WinScreen 會顯示在系統匣中。

安裝程式未經簽署，Windows 可能提示無法辨識。請點選 **其他資訊**，然後點選 **仍要執行**。
如需解除安裝，請開啟 Windows 的 **設定 → 應用程式 → 已安裝的應用程式**。

使用 [Scoop](https://scoop.sh) 時，兩行即可安裝（可攜版，由 Scoop 更新）：

```
scoop bucket add winscreen https://github.com/DarkLian/WinScreen
scoop install winscreen
```

## 快速上手

1. 點選要變更的視窗。
2. 按 **Ctrl+Alt+T** 置頂，按 **Ctrl+Alt+P** 開啟即時檢視，或按 **Ctrl+Alt+A** 新增浮動錨點。
3. 點選系統匣圖示開啟設定，以滑鼠右鍵點選可使用所有命令。
4. 按 **Ctrl+Alt+R** 把所有視窗恢復原樣。

| 操作 | 快捷鍵 |
| --- | --- |
| 置頂或取消置頂 | Ctrl+Alt+T |
| 開啟或關閉即時檢視 | Ctrl+Alt+P |
| 新增或移除浮動錨點 | Ctrl+Alt+A |
| 更透明或更不透明 | Ctrl+Alt+Down / Up |
| 開關預設透明度 | Ctrl+Alt+O |
| 開關滑鼠穿透 | Ctrl+Alt+C |
| 開關深色模式 | Ctrl+Alt+D |
| 開關玻璃效果 | Ctrl+Alt+G |
| 縮小為即時小圖塊 | Ctrl+Alt+W |
| 裁切或取消裁切 | Ctrl+Alt+X |
| 記住或忘記此程式的配置 | Ctrl+Alt+Shift+S |
| 還原此視窗 | Ctrl+Alt+U |
| 還原所有視窗 | Ctrl+Alt+R |
| 查看你的快捷鍵 | 按住 Ctrl+Alt |

**[使用指南](docs/USER_GUIDE.zh-TW.md)** 介紹了所有功能。

## 常見問題

### 這是 AI Slop 嗎？

這個專案的誕生純粹是出於熱情，以及想解決自己遇到的問題，只不過我選擇借助 AI 的力量來實現而已。

相容性和可靠性或許還有待檢驗，但這也正是我最需要社群幫忙的地方。光靠我自己使用，加上 AI 產生的測試，肯定還是會漏掉很多問題。畢竟我不可能測試所有的 Windows 版本、硬體配置和應用程式。如果沒有人回報問題，就算 AI 再擅長修 Bug，也根本不知道哪裡需要修。

我能做的是認真把關：改動都會在 Windows 10 和 Windows 11 上測試，還不夠穩定的功能會標為*實驗性*，收到的問題會去修，而不是放著不管。如果你遇到不好用的地方，歡迎[提出 Issue](https://github.com/DarkLian/WinScreen/issues)。

### 為什麼不直接用現有的成熟工具？

[PowerToys](https://github.com/microsoft/powertoys) 一直都有在積極維護，但它更著重於功能的廣度，對某些特定功能的深入增強相對有限。WinScreen 希望在這些方面提供補充，而不是重新做一套 PowerToys。

[WindowTop](https://windowtop.info/) 則是這個專案最主要的靈感來源。不過它是閉源軟體，而且部分功能需要付費。WinScreen 希望為想使用這些功能的人（包括我自己）提供一個免費、開源的選擇。

此外，由於沒有商業上的束縛，WinScreen 可以更自由地嘗試新想法，也能快速推出更新。我會盡量快速回應、快速迭代，修復問題，並加入大家真正需要的新功能——當然，希望每次更新都有充分的測試。

在尋找替代品的過程中，我也看過不少其他專案。有些早就停止維護，有些需要付費，還有些才是真正讓我覺得是 AI Slop 的東西：幾乎不更新、第一天就能發現的 Bug 過了很久還是沒修，連 GitHub 頁面都整理得亂七八糟。

至少在我目前找到的專案中，還沒有一個能同時滿足免費、開源、針對特定功能深入增強，以及持續維護這幾個條件的選擇。這也是我決定繼續開發 WinScreen 的原因。

### 這個專案會持續維護嗎？

我會盡力！

不過，WinScreen 終究是一個出於熱情、不以營利為目的的個人專案。社群的支持、回饋，甚至只是有人願意使用，對我來說都是很大的鼓勵。

我沒辦法承諾自己會永遠維護下去。但就算有一天我真的停下來了，WinScreen 仍然採用 MIT 授權，任何人都可以自由地 fork、修改，甚至接手繼續開發。

這不就是開源的精神嗎！

### 安全嗎？

WinScreen 完全開源，任何人都可以檢查程式碼，也可以請 AI 協助分析，或是直接從原始碼自行建置。

如果你對安全性有更高的要求，可以關閉自動更新，自行檢查每個版本的變更，甚至使用 AI 輔助審查程式碼後再自行編譯。

當然，開源本身不代表絕對安全，但至少所有程式碼都攤在陽光下，任何人都能檢查、質疑，或指出問題。我也歡迎大家回報任何安全疑慮。

## 更新

在設定中選擇 WinScreen 如何對待新版本：什麼都不做（預設）、告訴你，或在你關閉它時為你安裝。可攜版無法自行更新，
所以它會告訴你，並開啟新版本的頁面。手動更新時，先關閉 WinScreen，再執行新版安裝程式。
你的設定會保留。

## 告訴我們你的想法

WinScreen 由 DarkLian 在 AI 助手的協助下開發。最好的幫助就是告訴我們它用起來怎麼樣。
歡迎 [提交 issue](https://github.com/DarkLian/WinScreen/issues) 分享想法、回報問題，或說說讓你不順手的小地方。
**[參與貢獻](CONTRIBUTING.md)**（英文）說明了哪些回饋最有幫助。

如果 WinScreen 對你有用，也可以在 [Ko-fi](https://ko-fi.com/darklian) 上支持它。

## 自行建置

需要 `global.json` 中指定的 .NET 10 SDK（如要一併建置可選的增強停留元件，還需安裝 MSVC C++ 建置工具或透過 `WINSCREEN_ZIG` 指定 Zig）。執行 `.\build.ps1 -SkipInteractive`，安裝程式會出現在 `dist\local`。

每個功能在各種視窗上的表現，以及程式碼中在哪裡決定，請見[功能相容性](docs/FEATURE_COMPATIBILITY.md)（英文）。

## 程式碼簽署政策

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

WinScreen 已提出申請，但尚未獲准：SignPath Foundation 要求專案先有更多使用者。在此之前，發布的版本均未經簽署。
獲准後，安裝程式和 WinScreen 自己的程式檔案將由 GitHub Actions
從本儲存庫建置，並且只有在 SignPath 中經人工核准請求後才會簽署。

- **提交者和審查者：**[DarkLian](https://github.com/DarkLian) 在 AI 助手的協助下撰寫和審查 WinScreen 的程式碼。其他人的變更由 DarkLian 審查後才會合併。
  其他人無法修改程式碼或發布新版本。
- **核准者：**[DarkLian](https://github.com/DarkLian) 核准每個簽署請求和每個發布。
- **隱私**：WinScreen 不會把你或你電腦的任何資訊傳送到任何地方。只有在你選擇了解新版本或讓它為你安裝，或選擇 **檢查更新**
  時才會連網，而且只是向 GitHub 查詢最新版本（[GitHub 隱私權聲明](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)）。以網頁連結方式給玻璃設定的圖片或影片，會從該
  位址取得，因此該網站會像收到瀏覽器造訪一樣收到請求。它會在你的電腦上保留一份簡短的記錄，用來協助解決問題；除非你自己傳送，
  這份記錄不會離開你的電腦。

## 授權

[MIT](LICENSE)