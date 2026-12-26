using System.Collections.Generic;
using RimWorld;
using Verse;

namespace Exosuit
{
    /// <summary>Ammunition of a gun module, one charge per burst. Reloaded like any other reloadable apparel: by the pilot, or at the gantry.</summary>
    public class CompProperties_ModuleAmmo : CompProperties_ApparelReloadable
    {
        public CompProperties_ModuleAmmo()
        {
            compClass = typeof(CompModuleAmmo);
        }

        public override void ResolveReferences(ThingDef parentDef)
        {
            base.ResolveReferences(parentDef);
            chargeNoun = "WG_ModuleAmmo_Burst".Translate();
        }
    }

    /// <summary>Works without Combat Extended too; unlike the CE ammo backpack it holds bursts, not CE rounds. Only counts rounds. The gun's verb belongs to the weapon in hand, so this component offers none of its own.</summary>
    public class CompModuleAmmo : CompApparelReloadable, IVerbOwner
    {
        private static readonly List<VerbProperties> NoVerbs = new List<VerbProperties>();

        List<VerbProperties> IVerbOwner.VerbProperties => NoVerbs;

        List<Tool> IVerbOwner.Tools => null;

        public override IEnumerable<Gizmo> CompGetWornGizmosExtra()
        {
            foreach (Gizmo g in base.CompGetWornGizmosExtra())
            {
                yield return g;
            }
            if (Wearer?.Faction == Faction.OfPlayer)
            {
                yield return new Gizmo_ModuleAmmo(this);
            }
        }

        /// <summary>Whether the gun may fire; tells the player what is missing if not.</summary>
        public bool CheckLoaded(bool showMessage)
        {
            if (RemainingCharges > 0)
            {
                return true;
            }
            if (showMessage)
            {
                Messages.Message(DisabledReason(MinAmmoNeeded(true), MaxAmmoNeeded(true)), Wearer, MessageTypeDefOf.RejectInput, historical: false);
            }
            return false;
        }
    }

    /// <summary>A module weapon in the pilot's hands, fed from the module it belongs to.</summary>
    public class Verb_ShootModuleAmmo : Verb_Shoot
    {
        private CompModuleAmmo Ammo => EquipmentSource?.GetComp<CompApparelForcedWeapon>()?.ParentComp?.parent.GetComp<CompModuleAmmo>();

        public override bool Available() => base.Available() && (state == VerbState.Bursting || Ammo?.RemainingCharges != 0);

        public override bool ValidateTarget(LocalTargetInfo target, bool showMessages = true) =>
            Ammo?.CheckLoaded(showMessages) != false && base.ValidateTarget(target, showMessages);

        public override bool TryCastShot() => ModuleAmmoUtility.Fire(Ammo, burstShotsLeft == ShotsPerBurst, base.TryCastShot);
    }

    public static class ModuleAmmoUtility
    {
        public static bool Fire(CompModuleAmmo ammo, bool firstShot, System.Func<bool> shoot)
        {
            if (firstShot && ammo?.RemainingCharges == 0)
            {
                return false;
            }
            bool fired = shoot();
            if (fired && firstShot)
            {
                ammo?.UsedOnce();
            }
            return fired;
        }
    }
}
