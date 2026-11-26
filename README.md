# Исходники VideoFPS+

Код WPF-приложения для увеличения FPS видео и интерполяции изображений через RIFE-NCNN-Vulkan и FFmpeg.

## Файлы

- `VideoFPSPlus.csproj` — проект `net10.0-windows`, WPF + Windows Forms.
- `App.xaml`, `App.xaml.cs` — запуск приложения.
- `MainWindow.xaml`, `MainWindow.xaml.cs` — интерфейс, настройки, диалоги.
- `VideoInterpolator.cs` — FFmpeg/ffprobe, RIFE, звук, автопоиск утилит, три режима картинок.

Внешние бинарники в исходники не входят.

## Зависимости

- [.NET 10 SDK](https://dotnet.microsoft.com/download) — только для сборки.
- [RIFE-NCNN-Vulkan](https://github.com/nihui/rife-ncnn-vulkan) · [сборки](https://github.com/nihui/rife-ncnn-vulkan/releases)
- [FFmpeg](https://ffmpeg.org/download.html) · [репозиторий](https://github.com/FFmpeg/FFmpeg)

Для работы положите `ffmpeg.exe`, `ffprobe.exe` и папку RIFE рядом с готовым exe.

## Сборка

```powershell
dotnet build
```

Самодостаточный один файл:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o publish
```

Программа ищет FFmpeg рядом с exe или в `PATH`, RIFE — рядом с exe или в подпапке `rife-*`.

При публикации на GitHub соблюдайте лицензии RIFE и FFmpeg.
