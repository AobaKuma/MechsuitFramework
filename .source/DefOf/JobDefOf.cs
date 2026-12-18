using RimWorld;
using Verse;

namespace Exosuit
{
    [DefOf, StaticConstructorOnStartup]
    public static class JobDefOf
    {
        /// <summary>
        /// 將組件從儲存位置搬運到維護港
        /// </summary>
        //public static JobDef WG_LoadComponent;
        /// <summary>
        /// 從維護塢插槽上移除並搬運組件
        /// </summary>
        //public static JobDef WG_RemoveComponent;

        /// <summary>
        /// 維修物品形式的組件
        /// </summary>
        public static JobDef WG_RepairComponent;

        /// <summary>
        /// 維修整備架上的組件
        /// </summary>
        public static JobDef WG_RepairAtGantry;

        /// <summary>
        /// 给维护坞上的装甲装载弹药
        /// </summary>
        public static JobDef WG_ReloadAtGantry;

        /// <summary>
        /// 右鍵選擇後 移動到維護塢並登上Walker
        /// </summary>
        public static JobDef WG_GetInWalkerCore;
        public static JobDef WG_GetInWalkerCore_NonDrafted;
        /// <summary>
        /// 右鍵選擇後 移動到維護塢並離開Walker
        /// </summary>
        public static JobDef WG_GetOffWalkerCore;

        /// <summary>
        /// 在walker里睡觉
        /// </summary>
        public static JobDef WG_SleepInWalkerCore;

        /// <summary>
        /// 右鍵選擇後 移動到彈射器
        /// </summary>
        public static JobDef WG_GetInEjector;

        /// <summary>
        /// 對倒地的自家龍騎兵右鍵後，攜帶對方到維護塢並使其離開Walker。
        /// </summary>
        public static JobDef WG_TakeToMaintenanceBay;

        /// <summary>
        /// 對倒地的自家龍騎兵右鍵後，攜帶對方到維護塢並使其離開Walker。
        /// </summary>
        public static JobDef WG_ReturnToBay;

        /// <summary>
        /// 對倒地的敵對龍騎兵右鍵後，原地在對方位置上讀條並在完成時原地使Walker分解為廢鐵與模塊，並使其離開Walker。
        /// </summary>
        public static JobDef WG_DisassembleWalkerCore;

        // 在整备架上安装模块
        public static JobDef WG_InstallModuleAtGantry;

        // 从整备架上卸载模块
        public static JobDef WG_RemoveModuleAtGantry;
        
        // 清空弹药背包（切换弹种时需要先清空）
        public static JobDef WG_ClearAmmoBackpack;

        // 不下机，站进龙门架等待整备与治疗（对接）
        public static JobDef WG_DockAtGantry;

        // 把瘫痪机体拖回龙门架（§7.4）
        public static JobDef WG_HaulDisabledFrame;

        // 原地拆解瘫痪机体，回收 ×0.5（§7.4）
        public static JobDef WG_SalvageDisabledFrame;

        // 破解龙门架上的敌方机体（§7.5）
        public static JobDef WG_HackCapturedFrame;

        // 医生强制分离永久锁定的驾驶员（§4）
        public static JobDef WG_ForceSeparateAtGantry;

        // 原地下机，把机体停在野外（§3）
        public static JobDef WG_GetOffInField;

        // 敌人夺取停放在野外的机体（§3）
        public static JobDef WG_SeizeFieldDock;

        // 把无法行动的驾驶员送上龙门架登机（§5）
        public static JobDef WG_CarryPilotToGantry;

        // 无人机返回母港（§6.4）
        public static JobDef MF_DroneReturn;

        // 登上已经出击的无人机（§6.3）
        public static JobDef MF_BoardDrone;

        // 在野外下机并把机体交给 AI（§6.3）
        public static JobDef MF_HandOverToAI;
    }
}
