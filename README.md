# Avatar Music Player (VRChat · Modular Avatar)

现代化 VRChat Avatar 3.0 悬浮毛玻璃音乐播放器插件，支持 **Modular Avatar 非破坏式安装**、**封面自动取色主题**、**BC4/BC7 硬件压缩高清双语歌词**、**模型手指上下滑动歌单**、**多人触控与防误触锁定**、**全格式音频元数据自动解析** 以及 **VRChat 音频/贴图体积优化**。

<p align="center">
  <img src="docs/images/preview-lyrics-dark.png" alt="Avatar Music Player - DarkGlass 双语歌词主界面" width="880" />
</p>

---

## 效果预览

| 模型实景悬浮效果（封面自动取色毛玻璃） | Unity「音乐导入工具」编辑器界面 |
| :---: | :---: |
| ![模型实景悬浮效果](docs/images/preview-in-scene.jpg) | ![音乐导入工具界面](docs/images/preview-editor-tool.jpg) |

| 深色毛玻璃 · 同步双语歌词 (`DarkGlass`) | 手指上下滑动歌单 + 发光滚动条 |
| :---: | :---: |
| ![DarkGlass 同步双语歌词](docs/images/preview-lyrics-dark.png) | ![手指上下滑动歌曲列表](docs/images/preview-playlist.png) |

| 浅色毛玻璃 · 封面自动取色 (`LightGlass`) | 赛博霓虹 · 双色渐变光效 (`CyberNeon`) |
| :---: | :---: |
| ![LightGlass 浅色毛玻璃](docs/images/preview-theme-light.png) | ![CyberNeon 赛博霓虹](docs/images/preview-theme-cyber.png) |

---

## 核心特性

- **非破坏式安装（Modular Avatar + NDMF）**：不修改原模型的 FX Controller、Expressions Menu 与 Parameters；删除插件物体即可 100% 干净还原，NDMF 构建时自动同步并剥离编辑器组件。
- **现代化毛玻璃 3D 面板**：支持 `DarkGlass`、`LightGlass`、`CyberNeon` 三种视觉风格，**自动从专辑封面取样主题色**（24 桶色相聚类算法），切歌时主题色 0.25s 平滑过渡。
- **高清双语同步歌词（支持 1024/2048 分辨率切换）**：原生导入 `.lrc` 文件，支持同时间戳双语双行排版、平滑单调滚动（零回弹抖动）与纯音乐波形回退；支持在工具内一键切换 **`1024×1024` 轻量推荐** / **`2048×2048` 超清细腻** 歌词分辨率。
- **BC4 / BC7 硬件块压缩图集**：封面采用 `BC7`、歌名与歌词采用单通道 `BC4` 硬件压缩，较未压缩图集降低 **7.6× ~ 16.8×** 显存与磁盘占用（1024 轻量模式单曲仅约 `1.67 MB` 显存），并实时显示当前贴图显存与磁盘体积。
- **手指上下滑动歌曲列表**：支持**列表区直接手指上下划动**（划动防误触、单行轻点即播）与**右侧发光滚动条 1:1 连续拖拽**，0 额外显存复用封面与标题数组。
- **本人 & 其他玩家均可操作**：双层 `VRCContactReceiver`，支持世界固定（`VRCParentConstraint.FreezeToWorld`）及本人圆盘菜单一键**锁定他人操作**。
- **快捷导入与全格式元数据解析**：拖拽音频文件/文件夹或直接拖拽封面图片即可导入；零第三方依赖自动解析 **MP3 (ID3v2.2/2.3/2.4 + SYLT/USLT/APIC + ID3v1)**、**FLAC**、**OGG Vorbis**、**WAV / AIFF** 内嵌歌名、歌手、封面与同步歌词。
- **VRChat 音频体积压缩**：内置 `BalancedVRChat` / `HighQuality` / `UltraCompact` / `Custom` 压缩预设，非破坏式压缩打包流并实时显示真实 AssetBundle 打包体积。

---

## 环境依赖

- **Unity**：2022.3 LTS / Unity 6（Built-in Render Pipeline，PC VRChat）
- **VRChat Avatars SDK**：`3.10+`（支持原生 `VRCParentConstraint.FreezeToWorld` 与 `Box` Contact）
- **Modular Avatar**：`1.19+`（`nadena.dev.modular-avatar`）
- **NDMF**：`1.15+`（`nadena.dev.ndmf`）

---

## 安装与快速上手

### 1. 安装插件
- **方式 A（推荐）**：从 GitHub Releases 下载 `AvatarMusicPlayer-v1.0.0.unitypackage`，双击导入到你的 VRChat Avatar 工程。
- **方式 B**：将本仓库中的 `Assets/AvatarMusicPlayer` 文件夹复制到你的 Unity 工程 `Assets/` 目录下。

### 2. 非破坏式安装到模型
1. 在 Unity 顶部菜单打开 **`Tools > 音乐导入工具`**。
2. 在 Hierarchy 中选中你的 VRChat 模型根节点，点击工具右上角 **「安装到模型 (MA)」**（或直接把 `Assets/AvatarMusicPlayer/Prefabs/AvatarMusicPlayer.prefab` 拖到模型根节点下）。

### 3. 导入歌曲、封面与歌词
1. 直接从文件管理器将音频（`.mp3` / `.wav` / `.ogg` / `.flac`）、`.lrc` 歌词、封面图片或整个音乐文件夹拖入窗口顶部拖拽区；
   - 自动解析内嵌歌名、歌手、封面与歌词，自动配对同名 `.lrc` / 封面，并根据封面自动取样主题色；
   - 也可将图片（`.png` / `.jpg` / `.webp` 等）直接拖到曲目详情封面框或左侧列表缩略图上替换封面。
2. 如需控制 Avatar 上传体积与显存，可点击 **「🗜 一键压缩全部歌曲」**，并在 **「主题 · 体积优化 & 预览」** 页签中切换音频压缩预设及歌词/封面分辨率（`1024` 轻量 / `2048` 超清）。
3. 点击右上角 **「一键构建/更新」** 即可生效（即使忘记手动点击，进入 Gesture Manager 或上传时 NDMF 也会自动构建）。

---

## 目录结构

```text
Assets/AvatarMusicPlayer/
├─ Runtime/      # 数据模型与 AvatarMusicPlayer (IEditorOnly) 配置组件
├─ Editor/       # 音乐导入工具 UI、元数据解析器、音频压缩器、图集烘焙、MA/NDMF 构建器
├─ Shaders/      # Panel / Lyrics / Playlist / Frame 四个 PC VR 立体渲染 Shader
├─ Prefabs/      # 开箱即用的 AvatarMusicPlayer.prefab
├─ Generated/    # 自动生成的网格、材质、动画与圆盘菜单
└─ ImportedMusic/# 用户自行导入的音频与封面（已加入 .gitignore）
```

---

## License

MIT License — 详见 [LICENSE](LICENSE)。
