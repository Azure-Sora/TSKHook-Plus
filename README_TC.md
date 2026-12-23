# TSKHook

## [English](README.md)

星騎士mod (DMM Game Player版)

## 功能

1.8.0 會在空閒時預載常用選單的圖片。按 **F1 → Translation** 可分別控制圖片、預載及橫幅說明。開啟 **Updates → 本地預覽模式** 之後，插件約每兩秒檢查本地文字、修詞、圖片清單與劇情詞典，暫停公共 UI 資源包更新。已快取資料的畫面可能需要重新開啟。詳見 [1.8.0 說明](Extensions/docs/ui-refresh-1.8.0.md)。

1. 更改遊戲速度 (更快的Ready GO不好玩嗎?^^)
   ![3x speed](./img/3x.gif)
2. 內置遊戲截圖
3. FPS設定
4. [中文翻譯](Translation.md)
5. 遊戲視窗大小設定
6. 更改圖鑑放大縮小倍率

## 需求

1. Windows 10或以上
2. 星騎士 DMM Game Player版本

## 安裝方法

下載[Release](https://github.com/TSKModding/TSKHook/releases)
並解壓縮至您的星騎士安裝位置 `C:\Users\<username>\Twinkle_StarKnightsX`

## 設定

已安裝並成功載入 ConfigurationManager 時，按 F1 開啟設定；未載入時則重新讀取設定。管理器需要同時安裝其 IL2CPP 版的兩個 DLL。舊 `plugins/config.json` 只在首次執行時匯入，之後請使用 BepInEx 設定。Maintenance / 執行操作亦可重新讀取設定。完整安裝步驟與 UI 翻譯工作台請見 [本分支說明](README.md)。

| 欄位        | 預設值  | 說明                         |
|-----------|------|----------------------------|
| speed     | 0.5  | 加快/減慢遊戲速度 (每按一下)           | 
| fps       | 60   | 更改FPS值, 只會在遊戲開啟60FPS的情況下生效 |
| translate | true | 閣啟/關閉中文翻譯功能                |
| width     | 1280 | 遊戲視窗寬度                     |
| height    | 720  | 遊戲視窗高度                     | 
| zoom      | 1.0  | 角色立繪放大縮小倍率                 |

## 綁定鍵

| 按鍵   | 類型 | 說明                                       |
|------|----|------------------------------------------|
| F1   | 設定 | 已載入管理器時開啟設定，否則重新讀取設定                |
| F5   | 靜止 | 將遊戲暫時凍結                                  |
| F6   | 重設 | 將遊戲重設至正常速度                               | 
| F7   | 減少 | 減慢遊戲速度，視乎您的 `speed` 設定                   | 
| F8   | 增加 | 加快遊戲速度，視乎您的 `speed` 設定                   |
| F10  | 翻譯 | 重新載入介面文字、圖片與劇情詞典                  |
| F11  | 翻譯 | 開啟/關閉中文翻譯功能                              |
| F12  | 截圖 | 截取當前的遊戲畫面至`C:\Users\<username>\Pictures` |
| Ctrl | 跳過 | 按Ctrl能跳過文字，就像Galgame的Ctrl skip功能         |

## 貢獻

您可以PR一些有用的功能，例如戰鬥紀錄、360滿體提示之類，除了修改戰鬥數值

## 免責聲明

使用修改程式進行遊戲，均屬違規行為，可能導致帳號被封鎖。

本人概不負責。
