using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace VideoFPSPlus;

public enum ImageSubMode
{
    SingleFrame,
    FramesBetween,
    Sequence
}

public sealed record InterpolationOptions
{
    public string? VideoPath { get; init; }
    public IReadOnlyList<string> ImagePaths { get; init; } = Array.Empty<string>();
    public int Factor { get; init; } = 2;
    public double? ManualSourceFps { get; init; }
    public ImageSubMode ImageSubMode { get; init; }
    public int FramesBetween { get; init; } = 1;
    public double TimeStep { get; init; } = 0.5;
    public int OutputFps { get; init; } = 30;
    public string? Model { get; init; }
    public int? GpuId { get; init; }
    public bool SpatialTta { get; init; }
    public bool TemporalTta { get; init; }
    public bool Uhd { get; init; }
    public bool SavePngs { get; init; }
    public string? PngFolder { get; init; }
}

public sealed record InterpolationProgress(double Value, string Message);

public sealed class VideoInterpolator
{
    public static string? FindTool(string fileName)
    {
        var local = Path.Combine(AppContext.BaseDirectory, fileName);
        if (File.Exists(local))
        {
            return local;
        }

        var pathVariable = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathVariable))
        {
            return null;
        }

        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim('"'), fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }

    public static string? FindRife()
    {
        var local = FindTool("rife-ncnn-vulkan.exe");
        if (local is not null)
        {
            return local;
        }

        try
        {
            foreach (var directory in Directory.GetDirectories(AppContext.BaseDirectory, "rife-*"))
            {
                var candidate = Path.Combine(directory, "rife-ncnn-vulkan.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    public async Task RunAsync(
        string outputPath,
        string? rifeExecutable,
        InterpolationOptions options,
        IProgress<InterpolationProgress> progress)
    {
        var imagesMode = options.VideoPath is null;
        if (imagesMode && options.ImagePaths.Count < 2)
        {
            throw new InvalidOperationException("Нужны минимум две картинки.");
        }
        if (!imagesMode && !File.Exists(options.VideoPath!))
        {
            throw new FileNotFoundException("Исходное видео не найдено.", options.VideoPath);
        }

        if (options.Factor is not (2 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Поддерживаются только 2X и 4X.");
        }
        if (options.ManualSourceFps is <= 0 or > 240)
        {
            throw new ArgumentOutOfRangeException(nameof(options.ManualSourceFps),
                "Исходный FPS должен быть от 0,01 до 240.");
        }

        var ffmpeg = FindTool("ffmpeg.exe")
            ?? throw new InvalidOperationException("ffmpeg.exe не найден. Положите его рядом с программой или добавьте в PATH.");
        var ffprobe = FindTool("ffprobe.exe")
            ?? throw new InvalidOperationException("ffprobe.exe не найден. Положите его рядом с программой или добавьте в PATH.");
        var rife = rifeExecutable ?? FindRife()
            ?? throw new InvalidOperationException(
                "rife-ncnn-vulkan.exe не найден. Выберите папку RIFE в окне программы, " +
                "либо положите exe рядом с программой или в PATH.");
        if (!File.Exists(rife))
        {
            throw new InvalidOperationException(
                $"rife-ncnn-vulkan.exe не найден по выбранному пути: {rife}. Выберите папку RIFE заново.");
        }

        var rifeDirectory = Path.GetDirectoryName(rife) ?? AppContext.BaseDirectory;
        string? model;

        if (imagesMode)
        {
            model = options.Model;
            if (string.IsNullOrWhiteSpace(model))
            {
                model = options.ImageSubMode == ImageSubMode.Sequence && options.Factor == 2
                    ? "rife-v2.3"
                    : "rife-v4";
            }
            if (!Directory.Exists(Path.Combine(rifeDirectory, model)))
            {
                throw new InvalidOperationException($"Модель '{model}' не найдена в папке RIFE: {rifeDirectory}");
            }

            var isV4 = IsV4(model);
            var needsStep = options.ImageSubMode != ImageSubMode.Sequence;
            var needsCount = options.ImageSubMode == ImageSubMode.Sequence && options.Factor != 2;
            if ((needsStep || needsCount) && !isV4)
            {
                throw new InvalidOperationException(
                    "Для выбранного режима нужна модель rife-v4 (или rife-v4.6): " +
                    "только она поддерживает -s и -n.");
            }
        }
        else if (options.Factor == 4)
        {
            model = new[] { "rife-v4", "rife-v4.6" }
                .FirstOrDefault(name => Directory.Exists(Path.Combine(rifeDirectory, name)));
            if (model is null)
            {
                throw new InvalidOperationException(
                    "Для 4X rife-ncnn-vulkan требует модель rife-v4 (или rife-v4.6). " +
                    "Положите папку модели рядом с rife-ncnn-vulkan.exe.");
            }
        }
        else
        {
            model = null;
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), "VideoFPSPlus_" + Guid.NewGuid().ToString("N"));
        var framesDirectory = Path.Combine(tempRoot, "frames");
        var outputFramesDirectory = Path.Combine(tempRoot, "out");
        Directory.CreateDirectory(framesDirectory);
        Directory.CreateDirectory(outputFramesDirectory);

        try
        {
            progress.Report(new InterpolationProgress(5, "Подготовка…"));
            string outputRate;
            int inputFrameCount;
            string? audioSource = null;

            if (!imagesMode)
            {
                var (detectedFps, numerator, denominator) = await GetFrameRateAsync(ffprobe, options.VideoPath!);
                if (options.ManualSourceFps.HasValue)
                {
                    var sourceFps = options.ManualSourceFps.Value;
                    var scaled = (long)Math.Round(sourceFps * 1000);
                    outputRate = $"{scaled * options.Factor}/1000";
                    progress.Report(new InterpolationProgress(
                        10, $"Исходный FPS задан вручную: {sourceFps:0.###} (в файле {detectedFps:0.###})"));
                }
                else
                {
                    outputRate = $"{numerator * options.Factor}/{denominator}";
                }

                progress.Report(new InterpolationProgress(15, "Извлечение кадров…"));
                await RunProcessAsync(ffmpeg, new[]
                {
                    "-hide_banner", "-loglevel", "error", "-nostdin", "-y",
                    "-i", options.VideoPath!,
                    "-map", "0:v:0",
                    "-fps_mode", "passthrough",
                    "-start_number", "1",
                    Path.Combine(framesDirectory, "frame_%08d.png")
                });
                inputFrameCount = Directory.GetFiles(framesDirectory, "*.png").Length;
                if (inputFrameCount < 2)
                {
                    throw new InvalidOperationException("Не удалось извлечь минимум два кадра. Проверьте видеофайл.");
                }
                audioSource = options.VideoPath;
            }
            else
            {
                progress.Report(new InterpolationProgress(15, "Проверка изображений…"));
                inputFrameCount = await ValidateImagesAsync(
                    ffprobe,
                    options.ImagePaths,
                    framesDirectory,
                    copyToFrames: options.ImageSubMode == ImageSubMode.Sequence);
                outputRate = options.ImageSubMode == ImageSubMode.Sequence
                    ? $"{options.OutputFps * options.Factor}/1"
                    : $"{options.OutputFps}/1";
            }

            if (imagesMode && options.ImageSubMode == ImageSubMode.SingleFrame)
            {
                progress.Report(new InterpolationProgress(55, "Создание промежуточного кадра…"));
                var pairArguments = new List<string>
                {
                    "-0", options.ImagePaths[0],
                    "-1", options.ImagePaths[1],
                    "-o", outputPath
                };
                pairArguments.AddRange(BuildRifeOptions(model, options));
                if (IsV4(model!))
                {
                    pairArguments.AddRange(new[] { "-s", options.TimeStep.ToString("0.00", CultureInfo.CurrentCulture) });
                }
                await RunProcessAsync(rife, pairArguments, rifeDirectory);
                if (!File.Exists(outputPath))
                {
                    throw new InvalidOperationException("rife-ncnn-vulkan не создал выходной кадр.");
                }
                if (options.SavePngs && !string.IsNullOrEmpty(options.PngFolder))
                {
                    Directory.CreateDirectory(options.PngFolder);
                    File.Copy(outputPath, Path.Combine(options.PngFolder, Path.GetFileName(outputPath)), true);
                }
                progress.Report(new InterpolationProgress(100, "Готово"));
                return;
            }

            var encodeDirectory = outputFramesDirectory;

            if (imagesMode && options.ImageSubMode == ImageSubMode.FramesBetween)
            {
                var count = options.FramesBetween;
                for (var i = 1; i <= count; i++)
                {
                    var timeStep = (double)i / (count + 1);
                    var framePath = Path.Combine(outputFramesDirectory, $"{i:D8}.png");
                    var pairArguments = new List<string>
                    {
                        "-0", options.ImagePaths[0],
                        "-1", options.ImagePaths[1],
                        "-o", framePath
                    };
                    pairArguments.AddRange(BuildRifeOptions(model, options));
                    pairArguments.AddRange(new[] { "-s", timeStep.ToString("0.0000", CultureInfo.CurrentCulture) });
                    await RunProcessAsync(rife, pairArguments, rifeDirectory);
                    progress.Report(new InterpolationProgress(
                        55 + 25.0 * i / count, $"Кадр {i} из {count}…"));
                }

                var finalDirectory = Path.Combine(tempRoot, "final");
                Directory.CreateDirectory(finalDirectory);
                await ConvertToPngAsync(ffmpeg, options.ImagePaths[0], Path.Combine(finalDirectory, "00000001.png"));
                for (var i = 1; i <= count; i++)
                {
                    File.Copy(
                        Path.Combine(outputFramesDirectory, $"{i:D8}.png"),
                        Path.Combine(finalDirectory, $"{i + 1:D8}.png"),
                        true);
                }
                await ConvertToPngAsync(ffmpeg, options.ImagePaths[1], Path.Combine(finalDirectory, $"{count + 2:D8}.png"));
                encodeDirectory = finalDirectory;
            }
            else
            {
                progress.Report(new InterpolationProgress(55,
                    imagesMode ? "Интерполяция последовательности…" :
                    options.Factor == 2 ? "Интерполяция 2X…" : "Интерполяция 4X…"));

                var arguments = new List<string>
                {
                    "-i", framesDirectory,
                    "-o", outputFramesDirectory,
                    "-f", "%08d.png"
                };
                arguments.AddRange(BuildRifeOptions(model, options));
                if (model is not null && IsV4(model) && options.Factor > 1)
                {
                    arguments.AddRange(new[]
                    {
                        "-n", (inputFrameCount * options.Factor).ToString(CultureInfo.InvariantCulture)
                    });
                }
                await RunProcessAsync(rife, arguments, rifeDirectory);
            }

            if (Directory.GetFiles(encodeDirectory, "*.png").Length < 2)
            {
                throw new InvalidOperationException("rife-ncnn-vulkan не создал ожидаемое количество кадров.");
            }

            progress.Report(new InterpolationProgress(85, "Сборка видео…"));
            await EncodeAsync(ffmpeg, encodeDirectory, outputPath, audioSource, outputRate);

            if (options.SavePngs && !string.IsNullOrEmpty(options.PngFolder))
            {
                Directory.CreateDirectory(options.PngFolder);
                foreach (var file in Directory.GetFiles(encodeDirectory, "*.png"))
                {
                    File.Copy(file, Path.Combine(options.PngFolder, Path.GetFileName(file)), true);
                }
            }

            progress.Report(new InterpolationProgress(100, "Готово"));
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static bool IsV4(string model) => model.StartsWith("rife-v4", StringComparison.OrdinalIgnoreCase);

    private static List<string> BuildRifeOptions(string? model, InterpolationOptions options)
    {
        var arguments = new List<string>();
        if (model is not null)
        {
            arguments.AddRange(new[] { "-m", model });
        }
        if (options.GpuId.HasValue)
        {
            arguments.AddRange(new[] { "-g", options.GpuId.Value.ToString(CultureInfo.InvariantCulture) });
        }
        if (options.SpatialTta)
        {
            arguments.Add("-x");
        }
        if (options.TemporalTta)
        {
            arguments.Add("-z");
        }
        if (options.Uhd)
        {
            arguments.Add("-u");
        }
        return arguments;
    }

    private static async Task<int> ValidateImagesAsync(
        string ffprobe,
        IReadOnlyList<string> images,
        string framesDirectory,
        bool copyToFrames)
    {
        var allowed = new[] { ".png", ".jpg", ".jpeg", ".webp" };
        string? referenceSize = null;

        for (var i = 0; i < images.Count; i++)
        {
            var path = images[i];
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Изображение не найдено.", path);
            }
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (!allowed.Contains(extension))
            {
                throw new InvalidOperationException(
                    $"Неподдерживаемый формат '{extension}' у файла {Path.GetFileName(path)}. Нужен png, jpg или webp.");
            }

            var size = await GetImageSizeAsync(ffprobe, path);
            if (referenceSize is null)
            {
                referenceSize = size;
            }
            else if (!string.Equals(referenceSize, size, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Размеры картинок разные: {referenceSize} и {size}. RIFE требует одинаковый размер.");
            }

            if (copyToFrames)
            {
                File.Copy(path, Path.Combine(framesDirectory, $"{i + 1:D8}{extension}"), true);
            }
        }

        return images.Count;
    }

    private static async Task<string> GetImageSizeAsync(string ffprobe, string path)
    {
        var output = await RunProcessAsync(ffprobe, new[]
        {
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "stream=width,height",
            "-of", "csv=p=0:s=x",
            path
        });
        var line = output.Split('\n').FirstOrDefault(part => !string.IsNullOrWhiteSpace(part))?.Trim();
        return string.IsNullOrEmpty(line) ? "неизвестно" : line;
    }

    private static async Task ConvertToPngAsync(string ffmpeg, string source, string destination)
    {
        await RunProcessAsync(ffmpeg, new[]
        {
            "-hide_banner", "-loglevel", "error", "-nostdin", "-y",
            "-i", source,
            "-frames:v", "1",
            destination
        });
    }

    private static async Task EncodeAsync(
        string ffmpeg,
        string framesDirectory,
        string outputPath,
        string? audioSource,
        string rate)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-nostdin", "-y",
            "-framerate", rate,
            "-start_number", "1",
            "-i", Path.Combine(framesDirectory, "%08d.png")
        };
        if (audioSource is not null)
        {
            arguments.AddRange(new[] { "-i", audioSource });
        }
        arguments.AddRange(new[] { "-map", "0:v:0" });
        if (audioSource is not null)
        {
            arguments.AddRange(new[] { "-map", "1:a?" });
        }
        arguments.AddRange(new[]
        {
            "-c:v", "libx264",
            "-preset", "medium",
            "-crf", "18",
            "-pix_fmt", "yuv420p"
        });
        if (audioSource is not null)
        {
            arguments.AddRange(new[] { "-c:a", "aac", "-b:a", "192k" });
        }
        arguments.AddRange(new[] { "-movflags", "+faststart", outputPath });

        await RunProcessAsync(ffmpeg, arguments);
    }

    private static async Task<(double Fps, long Numerator, long Denominator)> GetFrameRateAsync(string ffprobe, string videoPath)
    {
        var output = await RunProcessAsync(ffprobe, new[]
        {
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "stream=avg_frame_rate,r_frame_rate",
            "-of", "default=noprint_wrappers=1:nokey=1",
            videoPath
        });

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Trim().Split('/');
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var numerator)
                && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var denominator)
                && numerator > 0 && denominator > 0)
            {
                return ((double)numerator / denominator, numerator, denominator);
            }
        }

        return (30, 30, 1);
    }

    private static async Task<string> RunProcessAsync(
        string executable,
        IEnumerable<string> arguments,
        string? workingDirectory = null)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (!string.IsNullOrEmpty(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        using var process = new Process { StartInfo = startInfo };
        var standardOutput = new StringBuilder();
        var standardError = new StringBuilder();

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (standardOutput)
                {
                    standardOutput.AppendLine(e.Data);
                }
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                lock (standardError)
                {
                    standardError.AppendLine(e.Data);
                }
            }
        };

        try
        {
            process.Start();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Не удалось запустить {executable}: {ex.Message}", ex);
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        await process.WaitForExitAsync();

        if (process.ExitCode != 0)
        {
            string tail;
            lock (standardError)
            {
                var lines = standardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
                tail = string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - 15)));
            }
            throw new InvalidOperationException(
                $"{Path.GetFileName(executable)} завершился с кодом {process.ExitCode}." +
                (string.IsNullOrWhiteSpace(tail) ? string.Empty : Environment.NewLine + tail));
        }

        lock (standardOutput)
        {
            return standardOutput.ToString();
        }
    }
}
