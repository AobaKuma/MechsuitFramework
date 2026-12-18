using RimWorld;
using Verse;

namespace Exosuit
{
    [DefOf, StaticConstructorOnStartup]
    public static class StatDefof
    {
        static StatDefof()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(StatDefof));
        }
        public static StatDef MF_Stat_Slot;
        public static StatDef MF_FlightRange;
        public static StatDef MF_BoardingTicks;
        public static StatDef MF_PilotBoardingSpeed;
        // 原版屬性，RimWorld.StatDefOf 沒有收錄
        public static StatDef MedicalOperationSpeed;
    }
}
