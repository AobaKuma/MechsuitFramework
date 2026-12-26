using CombatExtended;
using Verse;

namespace Exosuit.CE
{
    /// <summary><see cref="Verb_ShootModuleAmmo"/> for Combat Extended. The gun has no magazine of its own.</summary>
    public class Verb_ShootCEModuleAmmo : Verb_ShootCE
    {
        private CompModuleAmmo Ammo => EquipmentSource?.GetComp<CompApparelForcedWeapon>()?.ParentComp?.parent.GetComp<CompModuleAmmo>();

        public override bool Available() => base.Available() && (state == VerbState.Bursting || Ammo?.RemainingCharges != 0);

        public override bool ValidateTarget(LocalTargetInfo target, bool showMessages = true) =>
            Ammo?.CheckLoaded(showMessages) != false && base.ValidateTarget(target, showMessages);

        public override bool TryCastShot() => ModuleAmmoUtility.Fire(Ammo, burstShotsLeft == ShotsPerBurst, base.TryCastShot);
    }
}
