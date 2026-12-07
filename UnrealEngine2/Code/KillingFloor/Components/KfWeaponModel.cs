using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// The weapon model (first- or third-person) of a Killing Floor weapon. It adds a second muzzle and shell port for
/// dual pistols, which fire from alternate hands as in KF (<c>FlashBoneName</c>/<c>altFlashBoneName</c>). The
/// attachment objects are KF's own bones (<c>tip</c>, <c>Tip_Left</c>, <c>Shell_eject</c>...), found when the prefab is
/// built.
/// </summary>
[Title( "Killing Floor Weapon Model" )]
[Category( "Killing Floor" )]
[Icon( "precision_manufacturing" )]
public sealed class KfWeaponModel : BaseWeaponModel
{
	[Property] public GameObject RightMuzzle { get; set; }
	[Property] public GameObject RightShellEject { get; set; }
	/// <summary>The left gun's muzzle on dual pistols; null on everything else.</summary>
	[Property] public GameObject LeftMuzzle { get; set; }
	[Property] public GameObject LeftShellEject { get; set; }

	public bool IsDual => LeftMuzzle.IsValid();

	/// <summary>Points the muzzle and shell port at one gun and tells the graph which hand's fire clip to play.</summary>
	public void SetSide( bool left )
	{
		MuzzleGameObject = left && LeftMuzzle.IsValid() ? LeftMuzzle : RightMuzzle;
		ShellEjectGameObject = left && LeftShellEject.IsValid() ? LeftShellEject : RightShellEject;
		Renderer?.Animation.Parameters.TrySet( "fire_left", left );
	}
}
