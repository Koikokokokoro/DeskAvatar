using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeskAvatar;

public class LlmProfile
{
    public string Name { get; set; } = "默认线路";
    public string BaseUrl { get; set; } = "http://127.0.0.1:3425/v1";
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "mistral/zai-glm-5-3";

    public override string ToString() => string.IsNullOrWhiteSpace(Name) ? BaseUrl : Name;
}

/// <summary>
/// Standalone runtime helper for DeskAvatar (zero dependency on Open-LLM-VTuber).
/// Handles Win32 mic enumeration, recursive VRM/Live2D model scanning, /models fetching,
/// self-contained runtime/.venv path resolution, and local 0-VRAM TTS synthesis + caching.
/// </summary>
public static class VtuberConfigHelper
{
    /// <summary>Locate the app's own project/runtime root (checks AppContext.BaseDirectory first, then parent project dir).</summary>
    public static string ResolveAssetRoot(string subFolder)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, subFolder),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", subFolder)),
            Path.Combine(@"e:\agy-default\DeskAvatar", subFolder)
        };
        foreach (var c in candidates)
        {
            if (Directory.Exists(c)) return c;
        }
        return candidates[0];
    }

    public static string ResolveRuntimePython()
    {
        var runtimeDir = ResolveAssetRoot("runtime");
        var py = Path.Combine(runtimeDir, ".venv", "Scripts", "python.exe");
        return py;
    }

    public static string ResolveSenseVoiceModelDir()
    {
        var runtimeDir = ResolveAssetRoot("runtime");
        return Path.Combine(runtimeDir, "models", "sherpa-onnx-sense-voice-zh-en-ja-ko-yue-2024-07-17");
    }

    public static string DefaultLive2DModelsDir => ResolveAssetRoot(Path.Combine("assets", "live2d-models"));

    // ---- Win32 Microphone Enumeration (zero NuGet needed) ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WAVEINCAPSW
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint waveInGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern uint waveInGetDevCapsW(UIntPtr uDeviceID, out WAVEINCAPSW pwic, uint cbwic);

    public static List<string> GetMicrophones()
    {
        var list = new List<string> { "系统默认麦克风" };
        try
        {
            uint count = waveInGetNumDevs();
            for (uint i = 0; i < count; i++)
            {
                if (waveInGetDevCapsW((UIntPtr)i, out var caps, (uint)Marshal.SizeOf<WAVEINCAPSW>()) == 0)
                {
                    var name = caps.szPname?.Trim();
                    if (!string.IsNullOrEmpty(name) && !list.Contains(name))
                        list.Add(name);
                }
            }
        }
        catch { }
        return list;
    }

    // ---- Recursive Model Scanners (VRM & Live2D) ----
    public static List<string> ScanVrmModels(IEnumerable<string> dirs)
        => ScanFilesByPattern(dirs, "*.vrm");

    public static List<string> ScanLive2DModels(IEnumerable<string> dirs)
        => ScanFilesByPattern(dirs, "*.model3.json");

    private static List<string> ScanFilesByPattern(IEnumerable<string> dirs, string pattern)
    {
        var results = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir, pattern, SearchOption.AllDirectories))
                {
                    if (seen.Add(file))
                        results.Add(file);
                }
            }
            catch { }
        }
        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    // ---- Fetch /models from an OpenAI-compatible endpoint ----
    public static async Task<List<string>> FetchModelsAsync(string baseUrl, string apiKey)
    {
        var models = new List<string>();
        try
        {
            var handler = new HttpClientHandler { UseProxy = !baseUrl.Contains("127.0.0.1") && !baseUrl.Contains("localhost") };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            if (!string.IsNullOrWhiteSpace(apiKey))
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());

            var url = baseUrl.TrimEnd('/') + "/models";
            var resp = await client.GetAsync(url);
            if (!resp.IsSuccessStatusCode) return models;

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in dataEl.EnumerateArray())
                {
                    if (item.TryGetProperty("id", out var idEl) && !string.IsNullOrWhiteSpace(idEl.GetString()))
                        models.Add(idEl.GetString()!);
                }
            }
            models.Sort(StringComparer.OrdinalIgnoreCase);
        }
        catch { }
        return models;
    }

    // ---- Local 0-VRAM TTS Synthesis & Preset Voice Cache ----
    public static readonly string[] PresetPhrases =
    {
        "在听呢~ 请说！",
        "嗯？叫我啦？",
        "我在哦~",
        "诶嘿~ 摸头会变笨的啦！",
        "嗯嗯，好舒服~",
        "再摸一下也可以哦~",
        "呀！干嘛突然戳我啦！",
        "别戳啦，痒死了~",
        "喂，专心干活啦！",
        "喂！乱戳哪里呢！",
        "哼，不理你了！",
        // Tactile drag voice reactions (pre-cached for instant zero-latency playback)
        "唔嗯…头发要被揉乱啦~",
        "呼呼…摸头好舒服，再来一点~",
        "诶嘿~ 别把人家发型揉成鸡窝啦！",
        "嗯哼~ 这样摸头会犯困的哦~",
        "呜哇！脸要被扯变形啦！",
        "唔唔…松手啦，脸颊好痛哦！",
        "干嘛老捏我脸，又不是年糕！",
        "呜…再扯就要变大饼脸啦！",
        "呀，牵手就牵手，别乱甩嘛~",
        "诶？要带我去哪里玩呀？",
        "喂喂，轻点拉我的手啦~",
        "嘻嘻，你的手暖暖的呢~",
        "喂！突然抓我脚干嘛啦！",
        "呀！会站不稳摔倒的！",
        "快放下啦！坏蛋！",
        "再抬我脚我就要踢人了哦！",
        "呀啊！你手往哪儿放呢！",
        "变态！快拿开啦！",
        "呜哇！别突然乱碰那里啊！",
        "哼！再这样我要生气了哦！",
        "呀！别乱拽人家尾巴和裙子啦！",
        "呜…那里很敏感的，快停手！",
        "喂！裙摆被你弄乱啦！",
        "讨厌，别老是逗人家嘛~"
    };

    public static async Task<string> TranslateForTtsAsync(PetConfig cfg, string text)
    {
        if (!cfg.TtsTranslateEnabled || string.IsNullOrWhiteSpace(text)) return text;
        if (cfg.LlmProfiles == null || cfg.LlmProfiles.Count == 0) return text;
        int idx = Math.Clamp(cfg.TtsTranslateProfileIndex, 0, cfg.LlmProfiles.Count - 1);
        var prof = cfg.LlmProfiles[idx];
        if (prof == null || string.IsNullOrWhiteSpace(prof.BaseUrl) || string.IsNullOrWhiteSpace(prof.Model))
            return text;

        var lang = (cfg.TtsTranslateLang ?? "ja").Trim().ToLowerInvariant();
        var sysPrompt = lang switch
        {
            "en" => "You are a real-time anime desktop pet dubbing translator. Translate the user's line into natural, cute, spoken English. Output ONLY the translated line without quotes, explanations, or markdown.",
            "ko" => "당신은 귀여운 2D 데스크톱 펫의 실시간 더빙 번역가입니다. 입력된 대사를 자연스럽고 귀여운 구어체 한국어로 번역하세요. 번역문만 출력하고 설명이나 따옴표는 쓰지 마세요.",
            "zh" => "你是可爱二次元桌面宠物的实时配音翻译。请将输入的台词翻译成自然、活泼、口语化的简体中文。只输出译文本身，不要任何解释、引号或 Markdown。",
            _ => "你是可爱二次元桌面宠物的实时配音翻译。请将输入的台词翻译成自然、可爱、口语化的日语（日本語）。只输出日语译文本身，不要任何解释、括号注音、罗马音、引号或 Markdown。"
        };

        try
        {
            var endpoint = prof.BaseUrl.TrimEnd('/') + "/chat/completions";
            var handler = new HttpClientHandler { UseProxy = !endpoint.Contains("127.0.0.1") && !endpoint.Contains("localhost") };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
            if (!string.IsNullOrWhiteSpace(prof.ApiKey))
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", prof.ApiKey.Trim());

            var reqObj = new
            {
                model = prof.Model.Trim(),
                temperature = 0.3,
                max_tokens = 180,
                messages = new[]
                {
                    new { role = "system", content = sysPrompt },
                    new { role = "user", content = text }
                }
            };
            var resp = await client.PostAsync(endpoint, new StringContent(JsonSerializer.Serialize(reqObj), Encoding.UTF8, "application/json"));
            if (!resp.IsSuccessStatusCode) return text;
            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
            {
                var content = choices[0].GetProperty("message").GetProperty("content").GetString();
                if (!string.IsNullOrWhiteSpace(content))
                {
                    // Strip <think>...</think> if reasoning model is selected
                    var cleaned = Regex.Replace(content, @"<think>[\s\S]*?</think>", "", RegexOptions.IgnoreCase).Trim();
                    cleaned = cleaned.Trim('"', '“', '”', '「', '」', '\'', ' ');
                    if (!string.IsNullOrWhiteSpace(cleaned)) return cleaned;
                }
            }
        }
        catch { }
        return text;
    }

    public static async Task<(string? AudioFile, string? Error)> GeneratePreviewAudioAsync(
        PetConfig previewCfg)
    {
        var sample = "诶嘿，你好呀，这是当前语音音色的试听效果哦！";
        var spoken = await TranslateForTtsAsync(previewCfg, sample);
        return await SynthesizeToFileAsync(
            spoken, previewCfg.TtsEngine, previewCfg.EdgeVoice, previewCfg.EdgePitchHz,
            previewCfg.OpenAiTtsUrl, previewCfg.OpenAiTtsKey, previewCfg.OpenAiTtsModel, previewCfg.OpenAiTtsVoice,
            previewCfg.SherpaTtsModelDir, previewCfg.SherpaTtsSpeakerId, previewCfg.SherpaTtsSpeed
        );
    }

    public static async Task<string?> GetOrSynthesizeCachedSpeechBase64Async(PetConfig cfg, string text)
    {
        var clean = Regex.Replace(text ?? "", @"\[[^\]]+\]", "").Trim();
        if (string.IsNullOrWhiteSpace(clean)) return null;

        var transTag = cfg.TtsTranslateEnabled ? $"tr:{cfg.TtsTranslateLang}" : "tr:off";
        var voiceKey = cfg.TtsEngine == "openai_tts"
            ? $"{cfg.TtsEngine}|{cfg.OpenAiTtsModel}|{cfg.OpenAiTtsVoice}|{transTag}"
            : cfg.TtsEngine == "sherpa_tts"
                ? $"{cfg.TtsEngine}|{cfg.SherpaTtsModelDir}|{cfg.SherpaTtsSpeakerId}|{cfg.SherpaTtsSpeed:F2}|{transTag}"
                : $"{cfg.TtsEngine}|{cfg.EdgeVoice}|{cfg.EdgePitchHz}|{transTag}";
        var hashBytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes($"{voiceKey}|{clean}"));
        var hash = Convert.ToHexString(hashBytes)[..16].ToLowerInvariant();

        var cacheDir = Path.Combine(AppContext.BaseDirectory, "vrm", "voice_cache");
        Directory.CreateDirectory(cacheDir);
        var ext = cfg.TtsEngine == "sherpa_tts" ? ".wav" : ".mp3";
        var cachePath = Path.Combine(cacheDir, $"{hash}{ext}");

        if (File.Exists(cachePath) && new FileInfo(cachePath).Length > 100)
        {
            var cached = await File.ReadAllBytesAsync(cachePath);
            return Convert.ToBase64String(cached);
        }

        var spoken = await TranslateForTtsAsync(cfg, clean);
        var (tmpFile, _) = await SynthesizeToFileAsync(
            spoken, cfg.TtsEngine, cfg.EdgeVoice, cfg.EdgePitchHz,
            cfg.OpenAiTtsUrl, cfg.OpenAiTtsKey, cfg.OpenAiTtsModel, cfg.OpenAiTtsVoice,
            cfg.SherpaTtsModelDir, cfg.SherpaTtsSpeakerId, cfg.SherpaTtsSpeed
        );
        if (string.IsNullOrEmpty(tmpFile) || !File.Exists(tmpFile)) return null;
        try
        {
            var bytes = await File.ReadAllBytesAsync(tmpFile);
            await File.WriteAllBytesAsync(cachePath, bytes);
            return Convert.ToBase64String(bytes);
        }
        finally
        {
            try { File.Delete(tmpFile); } catch { }
        }
    }

    public static void PrewarmPresetVoicesInBackground(PetConfig cfg)
    {
        _ = Task.Run(async () =>
        {
            foreach (var phrase in PresetPhrases)
            {
                try { await GetOrSynthesizeCachedSpeechBase64Async(cfg, phrase); } catch { }
            }
        });
    }

    public static async Task<string?> SynthesizeSpeechBase64Async(PetConfig cfg, string text)
    {
        var clean = Regex.Replace(text ?? "", @"\[[^\]]+\]", "").Trim();
        if (string.IsNullOrWhiteSpace(clean)) return null;
        var spoken = await TranslateForTtsAsync(cfg, clean);
        var (file, _) = await SynthesizeToFileAsync(
            spoken, cfg.TtsEngine, cfg.EdgeVoice, cfg.EdgePitchHz,
            cfg.OpenAiTtsUrl, cfg.OpenAiTtsKey, cfg.OpenAiTtsModel, cfg.OpenAiTtsVoice,
            cfg.SherpaTtsModelDir, cfg.SherpaTtsSpeakerId, cfg.SherpaTtsSpeed
        );
        if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
        try
        {
            var bytes = await File.ReadAllBytesAsync(file);
            return Convert.ToBase64String(bytes);
        }
        finally
        {
            try { File.Delete(file); } catch { }
        }
    }

    public static async Task<(string? AudioFile, string? Error)> SynthesizeToFileAsync(
        string sampleText, string ttsEngine, string edgeVoice, int edgePitchHz,
        string openAiUrl, string openAiKey, string openAiModel, string openAiVoice,
        string sherpaModelDir = "", int sherpaSid = 0, double sherpaSpeed = 1.0)
    {
        var ext = ttsEngine == "sherpa_tts" ? ".wav" : ".mp3";
        var outFile = Path.Combine(Path.GetTempPath(), $"l2d_tts_{Guid.NewGuid():N}{ext}");

        try
        {
            if (ttsEngine == "edge_tts")
            {
                var pyExe = ResolveRuntimePython();
                if (!File.Exists(pyExe)) return (null, "未找到独立 runtime\\.venv\\Scripts\\python.exe");
                var voice = string.IsNullOrWhiteSpace(edgeVoice) ? "zh-CN-XiaoyiNeural" : edgeVoice.Trim();
                var pitch = Math.Clamp(edgePitchHz, -30, 50);
                var pitchStr = pitch >= 0 ? $"+{pitch}Hz" : $"{pitch}Hz";
                var code = $"import asyncio, edge_tts; asyncio.run(edge_tts.Communicate({JsonSerializer.Serialize(sampleText)}, {JsonSerializer.Serialize(voice)}, pitch={JsonSerializer.Serialize(pitchStr)}).save({JsonSerializer.Serialize(outFile)}))";
                var psi = new ProcessStartInfo
                {
                    FileName = pyExe,
                    Arguments = $"-c \"{code.Replace("\"", "\\\"")}\"",
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = Process.Start(psi);
                if (proc == null) return (null, "无法启动 TTS 合成进程");
                var err = await proc.StandardError.ReadToEndAsync();
                await proc.WaitForExitAsync();
                if (File.Exists(outFile) && new FileInfo(outFile).Length > 100)
                    return (outFile, null);
                return (null, string.IsNullOrWhiteSpace(err) ? "TTS 合成失败" : err.Trim().Split('\n').Last());
            }
            else if (ttsEngine == "sherpa_tts")
            {
                var pyExe = ResolveRuntimePython();
                if (!File.Exists(pyExe)) return (null, "未找到独立 runtime\\.venv\\Scripts\\python.exe");
                var scriptPath = Path.Combine(AppContext.BaseDirectory, "runtime", "sherpa_tts_synth.py");
                if (!File.Exists(scriptPath))
                {
                    var devScript = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "runtime", "sherpa_tts_synth.py"));
                    if (File.Exists(devScript)) scriptPath = devScript;
                }
                if (!File.Exists(scriptPath)) return (null, "未找到 runtime\\sherpa_tts_synth.py");

                var rawDir = string.IsNullOrWhiteSpace(sherpaModelDir) ? @"runtime\sherpa_tts\vits-zh-hf-fanchen-C" : sherpaModelDir.Trim();
                var modelDir = Path.IsPathRooted(rawDir) ? rawDir : Path.Combine(AppContext.BaseDirectory, rawDir);
                if (!Directory.Exists(modelDir))
                {
                    var devDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", rawDir));
                    if (Directory.Exists(devDir)) modelDir = devDir;
                }
                if (!Directory.Exists(modelDir)) return (null, $"未找到 Sherpa 模型目录：{rawDir}");

                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var speed = Math.Clamp(sherpaSpeed, 0.5, 1.8);
                var psi = new ProcessStartInfo
                {
                    FileName = pyExe,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add(scriptPath);
                psi.ArgumentList.Add("--text"); psi.ArgumentList.Add(sampleText);
                psi.ArgumentList.Add("--out"); psi.ArgumentList.Add(outFile);
                psi.ArgumentList.Add("--model-dir"); psi.ArgumentList.Add(modelDir);
                psi.ArgumentList.Add("--sid"); psi.ArgumentList.Add(Math.Max(0, sherpaSid).ToString(inv));
                psi.ArgumentList.Add("--speed"); psi.ArgumentList.Add(speed.ToString("F2", inv));

                using var proc = Process.Start(psi);
                if (proc == null) return (null, "无法启动 Sherpa TTS 进程");
                var err = await proc.StandardError.ReadToEndAsync();
                await proc.WaitForExitAsync();
                if (File.Exists(outFile) && new FileInfo(outFile).Length > 100)
                    return (outFile, null);
                return (null, string.IsNullOrWhiteSpace(err) ? "Sherpa TTS 合成失败" : err.Trim().Split('\n').Last());
            }
            else if (ttsEngine == "openai_tts")
            {
                if (string.IsNullOrWhiteSpace(openAiUrl)) return (null, "请先填写 TTS API 路径");
                var endpoint = openAiUrl.TrimEnd('/') + "/audio/speech";
                var handler = new HttpClientHandler { UseProxy = !endpoint.Contains("127.0.0.1") && !endpoint.Contains("localhost") };
                using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
                if (!string.IsNullOrWhiteSpace(openAiKey))
                    client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", openAiKey.Trim());

                var payload = JsonSerializer.Serialize(new
                {
                    model = string.IsNullOrWhiteSpace(openAiModel) ? "tts-1" : openAiModel.Trim(),
                    input = sampleText,
                    voice = string.IsNullOrWhiteSpace(openAiVoice) ? "alloy" : openAiVoice.Trim()
                });
                var resp = await client.PostAsync(endpoint, new StringContent(payload, Encoding.UTF8, "application/json"));
                if (!resp.IsSuccessStatusCode) return (null, $"HTTP {(int)resp.StatusCode}");
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                await File.WriteAllBytesAsync(outFile, bytes);
                return (outFile, null);
            }
            else
            {
                return (null, "当前仅支持 edge_tts 与 openai_tts");
            }
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }
}
