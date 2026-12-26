using Sandbox;

namespace ShadowsOfTheEmpire;

public sealed partial class GallBoss
{
	// 45EBA0 changes the transform in place. Slave I's second shot
	// receives the first direction, then rolls another pair of offsets.
	Vector3 GallBolt( Vector3 origin, Vector3 direction )
	{
		var angles = direction.EulerAngles;
		angles.yaw += 2 * Encounter.Roll() - 1;
		angles.pitch -= 2 * Encounter.Roll() - 1;
		var shot = angles.Forward;
		// 45FA52 and 4609F1 pass lifetime, speed, initial length and raw damage
		// to 401000. Use the existing finite initial sweep (401A4F).
		Encounter.Fire( GameObject, origin, shot, 150, Ship ? 15 : 9, Ship ? 10 : 3,
			Ship ? 1 : 2, EchoEncounter.ShotKind.Train );
		NpcFx.Muzzle( this, origin, 1, .2f );
		if ( !Ship ) NpcFx.SoundAt( this, 83, origin, 1, 18000 );
		return shot;
	}

	void GallMissile( Vector3 origin, Vector3 direction, Component victim )
	{
		if ( Encounter.GallWeapons is { } bank )
			Encounter.LaunchMissile( bank, GameObject, origin, direction, 0, victim, true );
	}

	void GallFlame( Vector3 origin, Vector3 direction )
	{
		if ( Encounter.GallWeapons is { } bank )
			Encounter.FettFlame( bank, GameObject, origin, direction );
	}
}

public sealed partial class EchoEncounter
{
	internal WeaponBank GallWeapons => weapons is { Retired: false } ? weapons : WeaponBank.Current;

	internal void FettFlame( WeaponBank bank, GameObject owner, Vector3 origin, Vector3 direction )
	{
		BindEffects( bank );
		// 45F370..45F4AD. Type 19 + Jedi (3) sends shot bit 0x80,
		// so this family-one effect may hit Humn unlike the player's 0x60.
		Emit( 22, owner, origin, VaryVelocity( direction, 20 ), direction );
	}
}
