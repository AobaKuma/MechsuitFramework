using RimWorld;
using UnityEngine;
using Verse;

namespace Exosuit
{
    [StaticConstructorOnStartup]
    public class Gizmo_ModuleAmmo : Gizmo
    {
        private static readonly Texture2D Full = SolidColorMaterials.NewSolidColorTexture(new Color(0.35f, 0.35f, 0.2f));
        private static readonly Texture2D Empty = SolidColorMaterials.NewSolidColorTexture(Color.clear);

        private readonly CompModuleAmmo ammo;

        public Gizmo_ModuleAmmo(CompModuleAmmo ammo)
        {
            this.ammo = ammo;
        }

        public override float GetWidth(float maxWidth) => 140f;

        public override GizmoResult GizmoOnGUI(Vector2 topLeft, float maxWidth, GizmoRenderParms parms)
        {
            Rect outer = new Rect(topLeft.x, topLeft.y, GetWidth(maxWidth), Height);
            Widgets.DrawWindowBackground(outer);
            Rect inner = outer.ContractedBy(6f);
            Text.Font = GameFont.Tiny;
            Widgets.Label(inner.TopHalf(), ammo.parent.LabelNoParenthesisCap);
            Rect bar = inner.BottomHalf();
            Widgets.FillableBar(bar, (float)ammo.RemainingCharges / ammo.MaxCharges, Full, Empty, doBorder: false);
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(bar, ammo.LabelRemaining);
            Text.Anchor = TextAnchor.UpperLeft;
            TooltipHandler.TipRegion(outer, "WG_ModuleAmmo_Tip".Translate(ammo.Props.ammoCountPerCharge, ammo.AmmoDef.label));
            return new GizmoResult(GizmoState.Clear);
        }
    }
}
