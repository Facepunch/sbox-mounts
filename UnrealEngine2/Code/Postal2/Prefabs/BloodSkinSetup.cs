using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed record BloodSkinSetup( string[] BloodSkins, int ViewSlot, int WorldSlot )
{
	public void Apply( BloodMeleeWeapon weapon, string mount )
	{
		weapon.BloodSkins = BloodSkins.Select( path => Material.Load( $"mount://{mount}/{path}" ) ).ToArray();
		weapon.ViewBloodSlot = ViewSlot;
		weapon.WorldBloodSlot = WorldSlot;
	}
}
