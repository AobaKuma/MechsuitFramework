// 当白昼倾坠之时
namespace Exosuit
{
    // 模块组件实现这个接口，就能在完全损坏和机体瘫痪时执行自订逻辑（§7.3），例如爆炸或漏油起火
    public interface IModuleWreckHandler
    {
        // 这个模块耐久归零、进入完全损坏时调用（模块仍穿在驾驶员身上）
        void OnModuleWrecked(Exosuit_Core core);

        // 机体核心归零、整台瘫痪时，对每个模块调用一次（驾驶员还没弹出）
        void OnFrameDisabled(Exosuit_Core core);
    }
}
