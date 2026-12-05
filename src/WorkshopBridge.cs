using System.Collections;
using System.Reflection;
using Godot;

namespace Sts2DependencyAssistant;

/// <summary>
/// 通过反射复用 AutoModSubscriber 的订阅队列与 Steamworks 下载接口。
/// 反射而非直接引用，目的是避免与 AutoModSubscriber 的具体程序集版本强绑定。
/// </summary>
internal static class WorkshopBridge
{
    private static readonly Type? MapType =
        Type.GetType("AutoModSubscriber.Protocol.ModWorkshopMap, AutoModSubscriber.Impl");

    private static readonly MethodInfo? TryGetMethod =
        MapType?.GetMethod("TryGet", BindingFlags.Public | BindingFlags.Static);

    private static readonly Type? SubscriberType =
        Type.GetType("AutoModSubscriber.Subscribe.WorkshopSubscriber, AutoModSubscriber.Impl");

    private static readonly PropertyInfo? InstanceProperty =
        SubscriberType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);

    private static readonly MethodInfo? SubmitMethod =
        SubscriberType?.GetMethod("Submit", BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance);

    private static readonly MethodInfo? PollMethod =
        SubscriberType?.GetMethod("Poll", BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance);

    private static readonly Type? SteamUgcType = Type.GetType("Steamworks.SteamUGC, Steamworks.NET");
    private static readonly Type? PublishedFileIdType = Type.GetType("Steamworks.PublishedFileId_t, Steamworks.NET");

    private static readonly MethodInfo? SubscribeItemMethod =
        SteamUgcType?.GetMethod("SubscribeItem", BindingFlags.Public | BindingFlags.Static);

    private static readonly MethodInfo? DownloadItemMethod =
        SteamUgcType?.GetMethod("DownloadItem", BindingFlags.Public | BindingFlags.Static);

    private static readonly MethodInfo? GetItemInstallInfoMethod =
        SteamUgcType?.GetMethod("GetItemInstallInfo", BindingFlags.Public | BindingFlags.Static);

    private static readonly MethodInfo? GetItemDownloadInfoMethod =
        SteamUgcType?.GetMethod("GetItemDownloadInfo", BindingFlags.Public | BindingFlags.Static);

    private static readonly MethodInfo? GetItemStateMethod =
        SteamUgcType?.GetMethod("GetItemState", BindingFlags.Public | BindingFlags.Static);

    /// <summary>Steam 项目下载状态查询（反射，避免编译期强引用程序集版本）。</summary>
    public sealed record DownloadProgress(
        bool IsDownloading,
        bool IsInstalled,
        bool NeedsUpdate,
        ulong BytesDownloaded,
        ulong BytesTotal,
        float Fraction)
    {
        public static readonly DownloadProgress None = new(false, false, false, 0, 0, 0f);
    }

    public static DownloadProgress GetProgress(ulong fileId)
    {
        if (fileId == 0 || PublishedFileIdType is null || GetItemDownloadInfoMethod is null)
        {
            return DownloadProgress.None;
        }

        try
        {
            var item = Activator.CreateInstance(PublishedFileIdType, fileId);
            if (item is null)
            {
                return DownloadProgress.None;
            }

            var stateArgs = new object[] { item };
            uint state = 0;
            if (GetItemStateMethod is not null)
            {
                var stateResult = GetItemStateMethod.Invoke(null, stateArgs);
                state = stateResult is uint u ? u : 0;
            }

            const uint installed = 4;
            const uint needsUpdate = 8;
            const uint downloading = 0x10;
            const uint pending = 0x20;
            var isDownloading = (state & (downloading | pending)) != 0;
            var isInstalled = (state & installed) != 0;
            var needsUpd = (state & needsUpdate) != 0;

            var args = new object?[] { item, 0UL, 0UL };
            var ok = GetItemDownloadInfoMethod.Invoke(null, args) as bool? ?? false;
            ulong downloaded = args[1] is ulong d ? d : 0;
            ulong total = args[2] is ulong t ? t : 0;
            var fraction = ok && total > 0 ? (float)downloaded / total : 0f;

            return new DownloadProgress(isDownloading, isInstalled, needsUpd, downloaded, total, fraction);
        }
        catch
        {
            return DownloadProgress.None;
        }
    }

    public static bool IsAvailable =>
        (SubscribeItemMethod is not null || DownloadItemMethod is not null) &&
        PublishedFileIdType is not null;

    public static string WorkshopPageUrl(ulong fileId) =>
        $"https://steamcommunity.com/sharedfiles/filedetails/?id={fileId}";

    public static string WorkshopSearchUrl(string manifestId) =>
        $"https://steamcommunity.com/workshop/browse/?appid=2868840&searchtext={Uri.EscapeDataString(manifestId)}";

    // 常见前置的已知工坊 ID：当 mod 被取消订阅、本地目录消失时，
    // 目录扫描无法反查，用此表兜底（ID 来自本机工坊订阅清单与已安装 manifest）。
    private static readonly Dictionary<string, ulong> KnownWorkshopIds =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // ── 通用前置库 ──
            ["BaseLib"] = 3737335127UL,
            ["BaseLibCompatibilityHelper"] = 3737335127UL,
            ["AutoModSubscriber"] = 3750485606UL,
            ["LoadOrderManager"] = 3747605109UL,
            ["MultiplayerModSync"] = 3762348066UL,
            ["STS2-RitsuLib"] = 3747602295UL,
            ["RitsuLib"] = 3747602295UL,
            ["SignatureLib"] = 3748986432UL,
            ["MpLib"] = 3792205243UL,
            ["JmcModLib"] = 3747526103UL,
            ["EnchantLib"] = 3827534573UL,
            ["ModConfig"] = 3747557003UL,

            // ── 常见内容 mod（被皮肤/美化包引为前置）──
            // 注意：以下映射仅为工坊标题匹配，未能验证目标 mod 的 manifest id。
            // 标题匹配存在误判先例：MaidenSuccubus 曾被匹配到 "Succubus Mod"，
            // 而后者真实 id 为 SCBSMOD。因此订阅后若发现不符，请手动取消；
            // 若已知正确 ID，覆盖此表即可。
            ["Amagichan"] = 3747858868UL,
            ["CiaoMin"] = 3841247964UL,
            ["DeepSeekWhale"] = 3844373727UL,
            ["JanusSpire2"] = 3807028911UL,
            ["Kokoro"] = 3748492598UL,
            ["Luluka"] = 3827078973UL,
            ["Ovelle"] = 3808712265UL,
            ["Remilia"] = 3792844198UL,
            ["SaibaMomoi"] = 3747543392UL,
            ["SmilingProfessor"] = 3840652043UL,
            ["StS2Aris"] = 3768482939UL,
            ["Sts2ModTranslator"] = 3752522987UL,
            ["TashkentSpire2"] = 3747818292UL,
            ["Unicorn"] = 3790319306UL

            // 说明：以下项目经核对后**未加入**映射，避免订阅错误 mod：
            // - SiChar（明日方舟终末地 Si）：NSFW 内容，工坊搜索不返回，ID 未知
            // - MaidenSuccubus（HibikiAmane 角色）：曾误映射到 3747626678，
            //   但该工坊项真实 id 为 SCBSMOD（Succubus Mod），故移除。
            //   其英文版 MaidenSuccubusEN 依赖 MaidenSuccubus >= 0.1.0。
            // - lihuowang2（道诡异仙李火旺 2）：曾误映射到 3762423517，
            //   实际那是 "The Runesmith 2 - Main Branch Version"，完全不相干。
            //   工坊搜索 "lihuowang" 可得 3807362354，但无法确认其 manifest id
            //   就是 lihuowang2（需订阅后读本地清单），因此不硬编码。
        };

    /// <summary>
    /// 该 mod 的工坊目录是否已存在于本地磁盘。
    /// 用于区分"真的没下载"与"下载了但游戏启动快照里没有"——
    /// 后者应提示重启，而不是让用户以为没装上。
    /// </summary>
    public static bool IsInstalledLocally(string manifestId) =>
        !string.IsNullOrWhiteSpace(manifestId) && TryScanWorkshopDirectory(manifestId, out _);

    public static bool TryGetFileId(string manifestId, out ulong fileId)
    {        fileId = 0;

        // 常见前置的已知 ID 优先，避免依赖本地目录是否还在
        if (KnownWorkshopIds.TryGetValue(manifestId, out var knownId))
        {
            fileId = knownId;
            return true;
        }

        // 优先复用 AutoModSubscriber 的映射（若已安装）
        if (TryGetMethod is not null)
        {
            try
            {
                var args = new object?[] { manifestId, 0UL };
                var ok = TryGetMethod.Invoke(null, args) as bool? ?? false;
                if (ok && args[1] is ulong id && id != 0)
                {
                    fileId = id;
                    return true;
                }
            }
            catch (Exception ex)
            {
                PluginLog.Warn($"AutoModSubscriber 映射失败，改用目录扫描: {ex.GetBaseException().Message}");
            }
        }

        // 兜底：直接扫描已订阅工坊目录的 manifest，不依赖任何第三方 mod
        if (TryScanWorkshopDirectory(manifestId, out fileId))
        {
            return true;
        }

        // 最后一层：后台网络搜索已解析出的结果（见 StartBackgroundIdResolution）
        if (SearchResolvedIds.TryGetValue(manifestId, out var searched) && searched != 0)
        {
            fileId = searched;
            return true;
        }

        return false;
    }

    // ─────────────────────────────────────────────────────────────
    // 网络兜底：按 mod id 搜索 Steam 工坊，解析出项目 ID
    //
    // 不使用 Steamworks 的 UGC 异步查询，因为它依赖游戏每帧调用
    // SteamAPI.RunCallbacks()，该行为无法保证；改用直接抓搜索页，
    // 请求-响应语义明确，失败也只是回退到手动搜索链接。
    //
    // 只在后台预解析，扫描本身保持同步不阻塞 UI。
    // 命中要求"标题包含 mod id"（忽略大小写），宁可漏判也不误判——
    // 订阅错误的 mod 比没有链接更糟。
    // ─────────────────────────────────────────────────────────────
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ulong> SearchResolvedIds =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> SearchFailedIds =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly System.Net.Http.HttpClient Http = CreateHttpClient();

    private static System.Net.Http.HttpClient CreateHttpClient()
    {
        var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        // Steam 会对无 UA 的请求返回不同页面结构
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36");
        return client;
    }

    /// <summary>对一批未映射的 mod id 并发做一次后台搜索解析（不阻塞调用方）。</summary>
    public static void StartBackgroundIdResolution(IEnumerable<string> manifestIds)
    {
        var targets = manifestIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Where(id => !KnownWorkshopIds.ContainsKey(id))
            .Where(id => !SearchResolvedIds.ContainsKey(id))
            .Where(id => !SearchFailedIds.ContainsKey(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (targets.Count == 0)
        {
            return;
        }

        PluginLog.Info($"开始后台解析 {targets.Count} 个未映射 mod 的工坊 ID");
        _ = Task.Run(async () =>
        {
            using var gate = new SemaphoreSlim(3); // 限制并发，避免触发 Steam 限流
            var tasks = targets.Select(async id =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    await ResolveOneAsync(id).ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }
            });

            await Task.WhenAll(tasks).ConfigureAwait(false);
            PluginLog.Info(
                $"后台解析完成：成功 {SearchResolvedIds.Count} 项，失败 {SearchFailedIds.Count} 项");
        });
    }

    private static async Task ResolveOneAsync(string manifestId)
    {
        try
        {
            var url = "https://steamcommunity.com/workshop/browse/" +
                      $"?appid=2868840&searchtext={Uri.EscapeDataString(manifestId)}" +
                      "&browsesort=textsearch&section=readytouseitems";

            var html = await Http.GetStringAsync(url).ConfigureAwait(false);

            // 取前若干个候选：id + 标题
            var matches = System.Text.RegularExpressions.Regex.Matches(
                html,
                @"filedetails/\?id=(\d+)""[^>]*>([^<]{2,160})");

            foreach (System.Text.RegularExpressions.Match m in matches)
            {
                if (!ulong.TryParse(m.Groups[1].Value, out var fileId) || fileId == 0)
                {
                    continue;
                }

                var title = m.Groups[2].Value.Trim();
                if (TitleMatchesManifestId(title, manifestId))
                {
                    SearchResolvedIds[manifestId] = fileId;
                    PluginLog.Info($"搜索解析成功：{manifestId} → {fileId}（{title}）");
                    return;
                }
            }

            SearchFailedIds[manifestId] = 1;
            PluginLog.Info($"搜索解析未命中（标题不匹配）：{manifestId}");
        }
        catch (Exception ex)
        {
            SearchFailedIds[manifestId] = 1;
            PluginLog.Warn($"搜索解析失败 {manifestId}：{ex.GetBaseException().Message}");
        }
    }

    /// <summary>
    /// 标题与 mod id 的匹配判定。要求较严：
    /// 标题需包含完整 mod id，或去掉常见前缀（StS2/STS2/Sts2）后的核心词。
    /// </summary>
    private static bool TitleMatchesManifestId(string title, string manifestId)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        if (title.Contains(manifestId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var prefix in new[] { "StS2", "STS2", "Sts2" })
        {
            if (manifestId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var core = manifestId.Substring(prefix.Length).Trim();
                if (core.Length >= 3 && title.Contains(core, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>某 id 的后台解析状态，供 UI 提示使用。</summary>
    public static string DescribeResolution(string manifestId) =>
        SearchResolvedIds.ContainsKey(manifestId) ? "已解析"
        : SearchFailedIds.ContainsKey(manifestId) ? "搜索未命中"
        : "解析中";

    // 工坊 mod 的清单文件名千差万别（lifemastermod.json / AllCharacterSig.json / mod_manifest.json 等），
    // 不能按固定文件名找。改为扫描项目录及其一级子目录下所有 json，读其 id 字段。
    private static readonly Lazy<Dictionary<string, ulong>> WorkshopIdIndex =
        new(BuildWorkshopIdIndex, LazyThreadSafetyMode.ExecutionAndPublication);

    private static bool TryScanWorkshopDirectory(string manifestId, out ulong fileId)
    {
        fileId = 0;
        try
        {
            var index = WorkshopIdIndex.Value;
            if (index.TryGetValue(manifestId, out var id) && id != 0)
            {
                fileId = id;
                return true;
            }
        }
        catch (Exception ex)
        {
            PluginLog.Warn($"扫描工坊目录失败: {ex.GetBaseException().Message}");
        }

        return false;
    }

    private static Dictionary<string, ulong> BuildWorkshopIdIndex()
    {
        var index = new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
        var workshopRoot = GetWorkshopRoot();
        if (string.IsNullOrEmpty(workshopRoot) || !Directory.Exists(workshopRoot))
        {
            PluginLog.Warn($"工坊目录不可用：{workshopRoot}");
            return index;
        }

        foreach (var dir in Directory.EnumerateDirectories(workshopRoot))
        {
            if (!ulong.TryParse(Path.GetFileName(dir), out var candidateId) || candidateId == 0)
            {
                continue;
            }

            foreach (var manifestPath in EnumerateManifestCandidates(dir))
            {
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifestPath));
                    if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object)
                    {
                        continue;
                    }
                    if (!doc.RootElement.TryGetProperty("id", out var idProp))
                    {
                        continue;
                    }

                    var id = idProp.GetString();
                    if (!string.IsNullOrWhiteSpace(id) && !index.ContainsKey(id))
                    {
                        index[id] = candidateId;
                    }
                }
                catch
                {
                    // 单个 manifest 解析失败不影响其他文件
                }
            }
        }

        PluginLog.Info($"工坊 ID 索引构建完成：{index.Count} 项");
        return index;
    }

    private static IEnumerable<string> EnumerateManifestCandidates(string workshopItemDir)
    {
        IEnumerable<string> top;
        try
        {
            top = Directory.EnumerateFiles(workshopItemDir, "*.json", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            yield break;
        }

        foreach (var file in top)
        {
            yield return file;
        }

        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.EnumerateDirectories(workshopItemDir);
        }
        catch
        {
            yield break;
        }

        foreach (var subDir in subDirs)
        {
            IEnumerable<string> inner;
            try
            {
                inner = Directory.EnumerateFiles(subDir, "*.json", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                continue;
            }

            foreach (var file in inner)
            {
                yield return file;
            }
        }
    }

    private static string GetWorkshopRoot()
    {
        try
        {
            var exePath = Godot.OS.GetExecutablePath();
            var gameDir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(gameDir))
            {
                return string.Empty;
            }

            // Steam 库布局：<library>/steamapps/common/Slay the Spire 2
            var steamApps = Path.GetDirectoryName(Path.GetDirectoryName(gameDir));
            if (string.IsNullOrEmpty(steamApps))
            {
                return string.Empty;
            }

            return Path.Combine(steamApps, "workshop", "content", "2868840");
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 订阅并优先下载一个工坊项目。SubscribeItem 使项目进入订阅列表，
    /// DownloadItem(itemId, true) 请求高优先级下载。
    /// </summary>
    public static bool SubscribeAndDownload(ulong fileId)
    {
        if (fileId == 0 || PublishedFileIdType is null)
        {
            return false;
        }

        var ok = true;
        try
        {
            var item = Activator.CreateInstance(PublishedFileIdType, fileId);
            if (item is null)
            {
                return false;
            }

            if (SubscribeItemMethod is not null)
            {
                SubscribeItemMethod.Invoke(null, new[] { item });
            }
            else
            {
                ok = false;
            }

            if (DownloadItemMethod is not null)
            {
                var result = DownloadItemMethod.Invoke(null, new object[] { item, true });
                ok &= result is bool b && b;
            }
            else
            {
                ok = false;
            }
        }
        catch (Exception ex)
        {
            PluginLog.Error($"SubscribeAndDownload({fileId}) 失败: {ex.GetBaseException().Message}");
            return false;
        }

        // 交由 AutoModSubscriber 的队列处理后续轮询与进度
        SubmitToSubscriber(fileId);
        return ok;
    }

    public static bool ForceDownload(ulong fileId)
    {
        if (fileId == 0 || PublishedFileIdType is null || DownloadItemMethod is null)
        {
            return false;
        }

        try
        {
            var item = Activator.CreateInstance(PublishedFileIdType, fileId);
            var result = DownloadItemMethod.Invoke(null, new object?[] { item, true });
            return result is bool b && b;
        }
        catch (Exception ex)
        {
            PluginLog.Error($"ForceDownload({fileId}) 失败: {ex.GetBaseException().Message}");
            return false;
        }
    }

    /// <summary>
    /// 复用 AutoModSubscriber 的订阅队列。Submit 需要一个包含 ManifestId 与 FileId 的元组集合，
    /// 这里用反射构造，避免编译期依赖其程序集版本。
    /// </summary>
    private static void SubmitToSubscriber(ulong fileId)
    {
        try
        {
            var instance = InstanceProperty?.GetValue(null);
            if (instance is null || SubmitMethod is null)
            {
                return;
            }

            // 构造 IEnumerable<(string, ulong)>：AutoModSubscriber.Submit 的参数类型
            var tupleType = typeof(ValueTuple<,>).MakeGenericType(typeof(string), typeof(ulong));
            var tuple = Activator.CreateInstance(tupleType, "", fileId);
            var listType = typeof(List<>).MakeGenericType(tupleType);
            var list = (IList)Activator.CreateInstance(listType)!;
            list.Add(tuple);
            SubmitMethod.Invoke(instance, new object[] { list });
        }
        catch (Exception ex)
        {
            // 队列不可用不影响 Steam 原生订阅本身
            PluginLog.Warn($"提交订阅队列失败（Steam 订阅仍有效）: {ex.GetBaseException().Message}");
        }
    }

    public static void PollSubscriber()
    {
        try
        {
            var instance = InstanceProperty?.GetValue(null);
            if (instance is not null && PollMethod is not null)
            {
                PollMethod.Invoke(instance, null);
            }
        }
        catch (Exception ex)
        {
            PluginLog.Warn($"Poll 失败: {ex.GetBaseException().Message}");
        }
    }
}

internal static class PluginLog
{
    private const string Prefix = "[DependencyAssistant]";

    public static void Info(string message) => GD.Print($"{Prefix} {message}");
    public static void Warn(string message) => GD.PushWarning($"{Prefix} {message}");
    public static void Error(string message) => GD.PushError($"{Prefix} {message}");
}
