using GoldSrc.HalfLife;

namespace GoldSrc.CrackLife;

[Title( "Satchel Charge" ), Category( "Crack-Life" )]
[WeaponPickup( "satchel", "satchels", 5, WeaponBucket.Explosive, 2, AlternateModel = "satchel_radio", SelectionBucket = 4, Weight = -10, Mount = "cracklife" )]
public sealed class Satchel : CrackLifeSatchel;

[Hide]
public abstract class CrackLifeSatchel : ClassicSatchel
{
	internal override bool DetonateWithPrimary => true;
	internal override GameMount ChargeMount => ContentMount;

	public override Ray AimRay => Owner.IsValid()
		? new Ray( Owner.WorldPosition + Vector3.Up * (Owner.CurrentHeight * 0.5f), Owner.EyeTransform.Forward )
		: base.AimRay;
}
