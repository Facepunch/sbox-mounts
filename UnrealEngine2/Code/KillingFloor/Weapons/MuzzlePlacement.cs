using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.KillingFloor.Weapons;

/// <summary>
/// Hand-tuned corrections to where a KF weapon's shots, projectiles, tracers and muzzle flash leave from. By default they
/// leave from KF's own muzzle bone (<c>tip</c>, or the fire class's <c>FlashBoneName</c>); on some meshes that bone isn't
/// at the barrel's end. An entry is the muzzle's position in that bone's own space (its local position under the bone,
/// in the mesh's units), so it follows the barrel through every animation.
/// <para>
/// To tune: add a <c>KfMuzzleTuner</c> to an object in a scene of your own and press <b>Build</b>. Fly around the
/// gallery, select a weapon's red <c>Muzzle</c> object and move it to the barrel's end with the move gizmo, then save
/// the scene. The tuner's <b>Export</b> button prints these three tables to the console; paste them here and
/// rebuild. In game, <c>kf_muzzle</c> shows a marker on the held gun's muzzles and <c>kf_muzzle x y z</c> moves one live.
/// </para>
/// </summary>
internal static class MuzzlePlacement
{
	/// <summary>First-person (view model) muzzles, by weapon class name. On dual pistols, the right gun's.</summary>
	static readonly Dictionary<string, Vector3> View = new( StringComparer.OrdinalIgnoreCase )
	{
	};

	/// <summary>The left gun's first-person muzzle on dual pistols, by weapon class name.</summary>
	static readonly Dictionary<string, Vector3> ViewLeft = new( StringComparer.OrdinalIgnoreCase )
	{
	};

	/// <summary>Third-person (world model) muzzles, by weapon class name.</summary>
	static readonly Dictionary<string, Vector3> World = new( StringComparer.OrdinalIgnoreCase )
	{
	};

	public static Vector3 For( WeaponInfo weapon, bool thirdPerson, bool left = false ) =>
		(thirdPerson ? World : left ? ViewLeft : View).TryGetValue( weapon.ClassName, out var offset ) ? offset : Vector3.Zero;
}
