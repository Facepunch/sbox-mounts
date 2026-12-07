using Sandbox;

namespace UnrealEngine2.KillingFloor.Weapons;

/// <summary>
/// Where a KF third-person weapon mesh sits relative to the bone holding it. KF attaches these meshes to its own
/// <c>WeaponR_Bone</c>; KF characters (survivors) hold them there exactly as KF does. Tune per weapon class in
/// <see cref="Overrides"/> (applies to every holder), or for s&amp;box characters in <see cref="CitizenNudge"/>.
/// </summary>
internal static class HoldPlacement
{
	static readonly System.Collections.Generic.Dictionary<string, Transform> Overrides = new( System.StringComparer.OrdinalIgnoreCase );

	public static Transform For( WeaponInfo weapon )
	{
		if ( Overrides.TryGetValue( weapon.ClassName, out var placement ) ) return placement;
		return Transform.Zero;
	}

	/// <summary>
	/// How far a gun is moved on an s&amp;box character (attached to the citizen's <c>hold_r</c>), in the hand's axes
	/// (inches; for every gun hold, x points along the barrel and z up). KF's mesh origin sat the guns slightly forward of
	/// and above the citizen's hands, so they come back and down a little. Melee and other non-gun holds stay put: their
	/// hand axes point elsewhere.
	/// </summary>
	public static Vector3 CitizenNudge( string holdType ) => holdType switch
	{
		WeaponHolds.Pistol or WeaponHolds.DualPistols or WeaponHolds.Smg or WeaponHolds.Rifle or WeaponHolds.Shotgun
			or WeaponHolds.Shoulder => new Vector3( -1.5f, 0, -1f ),
		_ => Vector3.Zero,
	};
}
