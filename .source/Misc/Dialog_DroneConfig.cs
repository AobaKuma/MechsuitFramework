using UnityEngine;
using Verse;

namespace Exosuit
{
    // 单台无人机的返航门槛与守备半径；没动过的项目跟着模组设定走。关闭视窗时套用
    public class Dialog_DroneConfig : Window
    {
        private readonly CompExosuitDrone drone;
        private readonly DroneConfig draft = new();

        public override Vector2 InitialSize => new(480f, 320f);

        public Dialog_DroneConfig(CompExosuitDrone drone)
        {
            this.drone = drone;
            draft.CopyFrom(drone.Config);
            doCloseX = true;
            doCloseButton = true;
            absorbInputAroundWindow = true;
            forcePause = true;
        }

        public override void DoWindowContents(Rect inRect)
        {
            Listing_Standard listing = new() { maxOneColumn = true };
            listing.Begin(inRect);
            Text.Font = GameFont.Medium;
            listing.Label("MF_Drone_Config".Translate() + ": " + drone.Pawn.LabelShort);
            Text.Font = GameFont.Small;
            listing.GapLine();
            Slider(listing, "MF_Settings_DroneReturnStructure", ref draft.returnStructure, draft.ReturnStructure, 0f, 0.95f, true);
            Slider(listing, "MF_Settings_DroneReturnFuel", ref draft.returnFuel, draft.ReturnFuel, 0f, 0.95f, true);
            bool before = draft.ReturnOutOfAmmo;
            bool ammo = before;
            listing.CheckboxLabeled("MF_Settings_DroneReturnAmmo".Translate(), ref ammo, "MF_Settings_DroneReturnAmmo_Desc".Translate());
            if (ammo != before) draft.returnOutOfAmmo = ammo;
            Slider(listing, "MF_Settings_DroneGuardRadius", ref draft.guardRadius, draft.GuardRadius, 5f, 55f, false);
            listing.Gap();
            if (listing.ButtonText("MF_Drone_Config_Reset".Translate())) draft.CopyFrom(null);
            listing.End();
        }

        private static void Slider(Listing_Standard listing, string key, ref float? value, float current, float min, float max, bool percent)
        {
            string shown = percent ? current.ToStringPercent() : current.ToString("F0");
            float changed = listing.SliderLabeled(key.Translate(shown), current, min, max, 0.6f, (key + "_Desc").Translate());
            changed = percent ? Mathf.Round(changed * 100f) / 100f : Mathf.Round(changed);
            if (!Mathf.Approximately(changed, current)) value = changed;
        }

        public override void PreClose()
        {
            base.PreClose();
            drone.ApplyConfig(draft.returnStructure, draft.returnFuel, draft.returnOutOfAmmo, draft.guardRadius);
        }
    }
}
