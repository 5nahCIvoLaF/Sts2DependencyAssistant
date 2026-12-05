using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;

namespace Sts2DependencyAssistant;

/// <summary>
/// ModelDb.Init 的 ModelId 去重（兼容性修复）。
///
/// 崩溃机理（已反编译确认）：
///   AbstractModel 构造函数里做
///       var id = ModelDb.GetId(type);
///       if (ModelDb.GetByIdOrNull(id) != null) throw DuplicateModelException;
///   而 ModelDb.Init 是
///       foreach (var type in array) { Activator.CreateInstance(type); _contentById[id] = value; }
///   —— Init 自身不查重，重复检测在构造函数内，一旦抛出就中断整个启动。
///
/// 典型触发场景：两个 mod 各自携带"同名同 ModelId"的类型
/// （例如 Nicolit 与 EroGame-Clear 都注册 LongswordIronGate）。
/// 此时 AllAbstractModelSubtypes 里存在两个**不同的 Type 对象**但 GetId 结果相同，
/// HashSet<Type> 无法去重，Init 会构造两次，第二次抛异常。
///
/// 修复：在 Init 前按 ModelId 去重，同 ID 只保留第一个，已注册的也跳过。
/// 代价：被跳过的那个 mod 的对应类型不会注册（该内容缺失），
///       但游戏可以正常启动，不会崩溃。这份取舍是刻意的：
///       能启动并玩到大部分内容，优于整个游戏打不开。
///
/// 对健康的 mod 组合零影响：无重复时 filtered.Count == source.Length，直接原样返回。
/// 任何异常都回退原行为，补丁本身不会成为新的故障点。
/// </summary>
[HarmonyPatch(typeof(ModelDb), nameof(ModelDb.Init))]
internal static class ModelDbInitDedupPatch
{
    [HarmonyPrefix]
    private static void Prefix(ref Type[]? injectedModelTypes)
    {
        try
        {
            var source = injectedModelTypes ?? ModelDb.AllAbstractModelSubtypes;
            if (source is null || source.Length == 0)
            {
                return;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var filtered = new List<Type>(source.Length);
            var duplicateId = 0;
            var alreadyRegistered = 0;
            var samples = new List<string>();

            foreach (var type in source)
            {
                if (type is null)
                {
                    continue;
                }

                string key;
                try
                {
                    key = ModelDb.GetId(type).ToString() ?? type.FullName ?? type.Name;
                }
                catch
                {
                    // GetId 依赖静态初始化，异常时退化为类型名
                    key = type.FullName ?? type.Name;
                }

                if (!seenIds.Add(key))
                {
                    duplicateId++;
                    if (samples.Count < 8)
                    {
                        samples.Add($"{key} ← {type.Name}");
                    }
                    continue;
                }

                if (ModelDb.Contains(type))
                {
                    alreadyRegistered++;
                    continue;
                }

                filtered.Add(type);
            }

            if (filtered.Count == source.Length)
            {
                return; // 无重复，保持原样
            }

            PluginLog.Warn(
                $"ModelDb.Init 去重：原 {source.Length} 项 → {filtered.Count} 项" +
                $"（同 ModelId 重复 {duplicateId}，已注册跳过 {alreadyRegistered}）。");

            if (samples.Count > 0)
            {
                PluginLog.Warn($"被跳过的重复模型 ID（仅列前 8 个）：{string.Join("、", samples)}");
            }

            injectedModelTypes = filtered.ToArray();
        }
        catch (Exception ex)
        {
            PluginLog.Warn($"ModelDb.Init 去重补丁异常，已回退原行为：{ex.GetBaseException().Message}");
        }
    }
}
