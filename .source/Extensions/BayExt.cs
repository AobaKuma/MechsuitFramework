using System.Collections.Generic;
using Verse;

namespace Exosuit
{
    // 龙门架能做什么（§2.5）。各功能只查这里的旗标，不写死 def 或类别。
    // 新旗标是可空值：子模组没填时由旧旗标推导，既有的整备龙门架不改 XML 也会支持新功能。
    public class BayExtension : DefModExtension
    {
        public bool canRepair = false;
        public bool canLoad = false;
        public bool canStyle = false;

        public bool? canDock;
        public bool? canTreat;
        public bool? canSwapModulesDocked;
        public bool? canAssistBoarding;
        public bool? canDeployUnmanned;
        public bool? acceptsDisabledFrame;
        public bool? canForceSeparate;
        public bool isTemporary = false;

        // 登机时间倍率；没填时为 2 − 工作速度（与旧公式相同）
        public float? boardingTimeFactor;

        private bool Maintains => canRepair || canLoad;

        public bool CanDock => canDock ?? Maintains;
        public bool CanTreat => canTreat ?? Maintains;
        public bool CanAssistBoarding => canAssistBoarding ?? Maintains;
        public bool CanSwapModulesDocked => canSwapModulesDocked ?? canRepair;
        public bool CanDeployUnmanned => canDeployUnmanned ?? canRepair;
        public bool AcceptsDisabledFrame => acceptsDisabledFrame ?? canRepair;
        public bool CanForceSeparate => canForceSeparate ?? canRepair;

        public static readonly BayExtension Default = new();

        // 检视字串用：列出支援的功能
        public IEnumerable<string> FeatureLabels()
        {
            if (canRepair) yield return "MF_BayFeature_Repair".Translate();
            if (canLoad) yield return "MF_BayFeature_Load".Translate();
            if (CanDock) yield return "MF_BayFeature_Dock".Translate();
            if (CanTreat) yield return "MF_BayFeature_Treat".Translate();
            if (CanAssistBoarding) yield return "MF_BayFeature_Assist".Translate();
            if (CanDeployUnmanned) yield return "MF_BayFeature_Unmanned".Translate();
        }
    }
}
