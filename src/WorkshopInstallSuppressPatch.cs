using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace Sts2DependencyAssistant;

/// <summary>
/// 批量订阅期间抑制游戏的「检测到新 mod」回调。
///
/// 背景：ModManager.OnSteamWorkshopItemInstalled 监听 Steam 的 ItemInstalled_t，
/// 每下载完一个工坊项目就 InvokeOnModDetected，游戏随之弹窗并尝试在运行中加载。
/// 一键下载十几项前置时会连续弹窗，打断用户操作。
///
/// 而且运行中加载 mod 本身不被官方推荐（模型/程序集状态已在启动时定型）。
/// 这里在批量订阅期间跳过该回调，让所有下载静默完成，等玩家重启后统一加载。
///
/// 仅在用户主动点「订阅并下载」期间生效，窗口关闭即恢复，
/// 不影响之后手动订阅的 mod 被正常检测。
/// </summary>
[HarmonyPatch(typeof(ModManager), "OnSteamWorkshopItemInstalled")]
internal static class WorkshopInstallSuppressPatch
{
    /// <summary>由订阅流程置位；true 时跳过游戏的运行时 mod 检测。</summary>
    public static volatile bool Suppress;

    private static bool Prefix()
    {
        if (!Suppress)
        {
            return true;
        }

        PluginLog.Info("已抑制本次工坊安装的运行时检测（批量订阅中）");
        return false;
    }
}
