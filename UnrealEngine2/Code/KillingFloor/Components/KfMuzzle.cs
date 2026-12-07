using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A weapon model's muzzle: a <see cref="KfBoneSocket"/> on KF's muzzle bone, at the bone-local position from
/// <c>Weapons/MuzzlePlacement.cs</c> (zero when the bone is already at the barrel's end). Shots, projectiles, tracers and
/// the muzzle flash leave from here. <c>kf_muzzle</c> moves it live and draws a marker on it.
/// </summary>
[Title( "Killing Floor Muzzle" )]
[Category( "Killing Floor" )]
[Icon( "my_location" )]
public sealed class KfMuzzle : KfBoneSocket
{
	/// <summary>Whether this is a third-person (world model) muzzle, for which table <c>kf_muzzle</c> prints.</summary>
	[Property] public bool ThirdPerson { get; set; }
	/// <summary>The left gun's muzzle on dual pistols.</summary>
	[Property] public bool Left { get; set; }
	/// <summary>The weapon class, for the line <c>kf_muzzle</c> prints.</summary>
	[Property] public string WeaponClass { get; set; }

	/// <summary>Draws a marker on every muzzle while tuning (<c>kf_muzzle</c>).</summary>
	public static bool ShowMarkers { get; set; }

	protected override void OnUpdate()
	{
		if ( !ShowMarkers ) return;
		Place();
		Scene.DebugOverlay.Sphere( new Sphere( WorldPosition, 0.6f ), Left ? Color.Cyan : Color.Red, overlay: true );
	}
}
