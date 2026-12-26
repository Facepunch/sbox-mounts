using System;

namespace EvolutionEngine;

/// <summary>The weapons that can be spawned. Their stats, names and models come from the game.</summary>
internal static class WarframeWeapons
{
	const string Holds = "/Lotus/Animations/Tenno/Movement/MeleeWeapon/";

	static readonly WeaponDefinition[] All =
	[
		// The first part holds the slide and the magazine below it, the second is the frame and the third a cartridge.
		new( "lex_prime", WeaponHost.Pistol, "/Lotus/Weapons/Tenno/Pistols/PrimeLex/PrimeLex", "/Lotus/Weapons/Tenno/Pistols/PrimeLex/PrimeLex.fbx", new Vector3( -0.6f, 0, -0.5f ) )
		{
			Muzzle = new( 7.09f, 0, 1.77f ), EjectionPort = new( 0.5f, -0.5f, 2.2f ), SightHeight = 3.1f,
			Parts = part => part < 2, FilterByTriangle = true,
			MovingPieces = [("slide", ( part, center ) => part == 0 && center.z > 0), ("magazine", ( part, center ) => part == 0 && center.z < 0)]
		},
		new( "lato", WeaponHost.Pistol, "/Lotus/Weapons/Tenno/Pistol/Pistol", "/Lotus/Weapons/Tenno/Pistols/SemiAuto/NewTenSemiAutoPistol/NewTenSemiAutoPistol.fbx", new Vector3( -0.9f, 0, -0.7f ) )
		{
			Muzzle = new( 7.25f, 0, 1.6f ), EjectionPort = new( 1.57f, -0.4f, 1.97f ), SightHeight = 2.4f
		},
		new( "vesper_77", WeaponHost.Pistol, "/Lotus/Weapons/Lasria/LasSilencedPistol/LasSilencedPistolWeapon", "/Lotus/Weapons/Lasria/LasSilencedPistol/LasSilencedPistol.fbx", new Vector3( -1.5f, 0, 0.4f ) )
		{
			Muzzle = new( 10.74f, 0, 2.38f ), EjectionPort = new( -0.8f, -0.7f, 2.5f ), SightHeight = 3.65f,
			MovingPieces = [("slide", ( _, center ) => center.x is > -1.2f and < -0.8f && center.z is > 2 and < 2.5f)],
			Magazine = ("/Lotus/Weapons/Lasria/LasSilencedPistol/LasSilencedPistolMagazine.fbx", new( new Vector3( -3.24f, 0, 0.62f ), Rotation.FromPitch( 17.1f ) ))
		},
		new( "bolto", WeaponHost.HeavyPistol, "/Lotus/Weapons/Tenno/Pistol/CrossBow", "/Lotus/Weapons/Tenno/Pistols/Akimbo/TennoAkimboPistol.fbx", new Vector3( -1, 0, -0.5f ) )
		{
			Muzzle = new( 11.4f, 0, 2 ), EjectionPort = new( 0, -0.6f, 1.8f ), SightHeight = 3.5f
		},
		new( "bronco", WeaponHost.Revolver, "/Lotus/Weapons/Tenno/Pistol/HandShotGun", "/Lotus/Weapons/Tenno/OneHandShotgun/OneHandedShotgun.fbx", new Vector3( 0.2f, 0, -0.2f ) )
		{
			Muzzle = new( 6.1f, 0, 2.6f ), EjectionPort = new( 1.8f, -0.8f, 0 ), SightHeight = 3.2f
		},

		new( "viper", WeaponHost.Rifle, "/Lotus/Weapons/Grineer/GrineerPistol/GrineerLightPistol", "/Lotus/Weapons/Grineer/Pistols/GrineerLightPistol/GrineerLightPistol.fbx", new Vector3( -1.7f, 0, -1 ) )
		{
			Muzzle = new( 5.7f, 0, 0.6f ), EjectionPort = new( 1.97f, -0.4f, 1 ), SightHeight = 1.7f,
			LeftHand = new( -5.5f, -0.4f, -1.7f )
		},
		new( "akstiletto", WeaponHost.Rifle, "/Lotus/Weapons/Tenno/Pistols/TennoUzi/TennoUzi", "/Lotus/Weapons/Tenno/Pistols/TennoUzi/TennoUzi.fbx", new Vector3( -0.6f, 0, -0.5f ) )
		{
			// The curved magazine on top is in the way of any sight, so this looks past its foot.
			Muzzle = new( 6.1f, 0, 1.3f ), EjectionPort = new( 1, -0.7f, 1.5f ), SightHeight = 2.9f,
			LeftHand = new( -7, -0.4f, -0.5f )
		},
		new( "baza", WeaponHost.Rifle, "/Lotus/Weapons/Tenno/LongGuns/TnSMG/TnSMGWeapon", "/Lotus/Weapons/Tenno/LongGuns/TnSMG/TnSMG.fbx", new Vector3( -0.9f, 0, -0.4f ) )
		{
			Muzzle = new( 14.2f, 0, 1.97f ), EjectionPort = new( 2, -0.9f, 2.5f ), SightHeight = 5.7f,
			Magazine = ("/Lotus/Weapons/Tenno/LongGuns/TnSMG/TnSMGClip.fbx", new( new Vector3( 5.19f, 0, 0.53f ) ))
		},

		new( "braton", WeaponHost.Rifle, "/Lotus/Weapons/Tenno/Rifle/Rifle", "/Lotus/Weapons/Corpus/LongGuns/RifleAuto/NewBraton/NewBraton.fbx", new Vector3( -1, 0, -1.3f ) )
		{
			Muzzle = new( 13.77f, 0, 2.1f ), EjectionPort = new( -4.7f, -0.8f, 3.9f ), SightHeight = 7.5f,
			Magazine = ("/Lotus/Weapons/Corpus/LongGuns/RifleAuto/NewBraton/NewBratonClip.fbx", new( new Vector3( 1.97f, 0, -0.39f ) ))
		},
		new( "boltor", WeaponHost.Rifle, "/Lotus/Weapons/Tenno/Rifle/BoltoRifle", "/Lotus/Weapons/Tenno/LongGuns/Boltor/Boltor.fbx", new Vector3( -1.2f, 0, -0.7f ) )
		{
			Muzzle = new( 23, 0, 1.65f ), EjectionPort = new( 1, -0.9f, 2.8f ), SightHeight = 6.8f
		},
		new( "latron_prime", WeaponHost.Rifle, "/Lotus/Weapons/Tenno/Rifle/LatronPrime", "/Lotus/Weapons/Tenno/LongGuns/PrimeLatron/PrimeLatron.fbx", new Vector3( -1.2f, 0, -0.7f ) )
		{
			Muzzle = new( 18.2f, 0, 2.3f ), EjectionPort = new( -1, -0.9f, 2.6f ), SightHeight = 6.8f
		},
		new( "grakata", WeaponHost.Rifle, "/Lotus/Weapons/Grineer/LongGuns/GrineerAssaultRifle/GrnAssaultRifle", "/Lotus/Weapons/Grineer/LongGuns/GrineerAssaultRifle/GrineerAssaultRifle.fbx", new Vector3( -1.1f, 0, -0.5f ) )
		{
			Muzzle = new( 17.8f, 0, 1.7f ), EjectionPort = new( 0, -0.8f, 1.5f ), SightHeight = 4.1f,
			// The round magazine and its three pins.
			MovingPieces = [("magazine", ( _, center ) => center.x < 0 && center.z < -5)]
		},
		new( "gorgon", WeaponHost.Rifle, "/Lotus/Weapons/Tenno/Rifle/HeavyRifle", "/Lotus/Weapons/Grineer/LongGuns/RifleHeavyAssault/GrineerRifleHeavyAssault.fbx", new Vector3( -0.6f, -0.44f, -0.5f ) )
		{
			Muzzle = new( 31.4f, -0.44f, 1.35f ), EjectionPort = new( 2, -2, 1 ), SightHeight = 8.1f,
			MovingPieces = [("magazine", ( _, center ) => center.x is > 2 and < 3 && center.y < -3 && center.z is > -4 and < -3)]
		},
		new( "ax_52", WeaponHost.Rifle, "/Lotus/Weapons/Lasria/AK47/TC2024AK47Weapon", "/Lotus/Weapons/Lasria/AK47/AK47.fbx", new Vector3( -0.7f, 0, 0.1f ) )
		{
			Muzzle = new( 23.1f, 0, 2 ), EjectionPort = new( 4.6f, -0.6f, 2.4f ), SightHeight = 4.7f,
			Magazine = ("/Lotus/Weapons/Lasria/AK47/AK47Mag.fbx", new( new Vector3( 3.09f, 0, 0.62f ) ))
		},
		new( "stradavar", WeaponHost.Rifle, "/Lotus/Weapons/Tenno/LongGuns/TennoTommyGun/TennoTommyGunRifle", "/Lotus/Weapons/Tenno/LongGuns/TennoTommyGun/TennoTommyGun.fbx", new Vector3( -1.3f, 0, -0.7f ) )
		{
			Muzzle = new( 21.4f, 0, 2.2f ), EjectionPort = new( 2, -0.9f, 1.8f ), SightHeight = 4.2f,
			// The drum on top and its cap.
			MovingPieces = [("magazine", ( _, center ) => center.x is > -1.6f and < -1.4f && center.z is > 2.7f and < 3.8f)]
		},

		new( "strun_prime", WeaponHost.Shotgun, "/Lotus/Weapons/Tenno/LongGuns/PrimeStrun/PrimeStrunWeapon", "/Lotus/Weapons/Tenno/LongGuns/PrimeStrun/PrimeStrun.fbx", new Vector3( -1.6f, 0, -0.7f ) )
		{
			Muzzle = new( 16.9f, 0, 0.45f ), EjectionPort = new( 2, -1.5f, 1.5f ), SightHeight = 6.6f
		},
		new( "hek", WeaponHost.Shotgun, "/Lotus/Weapons/Tenno/Shotgun/QuadShotgun", "/Lotus/Weapons/Grineer/LongGuns/QuadBarrel/QuadBarrelShotgun.fbx", new Vector3( -1.2f, 0, -0.5f ) )
		{
			Muzzle = new( 20.6f, 0, 3.1f ), EjectionPort = new( 0, -1.5f, 2.5f ), SightHeight = 5.1f
		},
		new( "boar_prime", WeaponHost.Rifle, "/Lotus/Weapons/Tenno/Shotgun/PrimeBoar", "/Lotus/Weapons/Tenno/LongGuns/PrimeBoar/PrimeBoar.fbx", new Vector3( -1.1f, 0, -0.6f ) )
		{
			Muzzle = new( 18.96f, 0, 0.87f ), EjectionPort = new( 0, -0.8f, 1.8f ), SightHeight = 6.3f
		},

		new( "snipetron", WeaponHost.Sniper, "/Lotus/Weapons/Tenno/Rifle/SniperRifle", "/Lotus/Weapons/Corpus/LongGuns/SniperRifle/CorpusSniperRifle.fbx", new Vector3( -1.4f, 0, -0.5f ) )
		{
			Muzzle = new( 31.5f, 0, 1.47f ), EjectionPort = new( -0.4f, -1.5f, 0.8f ),
			MovingPieces =
			[
				("magazine", ( _, center ) => center.x is > 1.5f and < 1.9f && center.z is > -0.9f and < -0.5f),
				// The covers on both sides and their handles.
				("bolt", ( _, center ) => center.x is > -0.6f and < 2.6f && MathF.Abs( center.y ) is > 0.9f and < 1.1f && center.z is > 0.6f and < 0.9f)
			]
		},
		new( "vectis", WeaponHost.Sniper, "/Lotus/Weapons/Tenno/Rifle/TennoSniperRifle", "/Lotus/Weapons/Tenno/LongGuns/SniperRifle/SniperRifle.fbx", new Vector3( -0.5f, 0, -1.4f ) )
		{
			Muzzle = new( 35.6f, 0, 1.9f ), EjectionPort = new( 2, -1.2f, 1.5f )
		},

		new( "tonkor", WeaponHost.Launcher, "/Lotus/Weapons/Grineer/LongGuns/GrnGrenadeLauncher/GrnGrenadeLauncher", "/Lotus/Weapons/Grineer/LongGuns/GrnGrenadeLauncher/GrnGrenadeLauncher.fbx", new Vector3( -1.5f, 0, -1.6f ) )
		{
			Muzzle = new( 13.9f, 0, 1.9f ), EjectionPort = new( -3, 0, 3 ),
			LeftHand = new( 0, -3, 2 )
		},

		new( "skana", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/LongSword/LongSword", "/Lotus/Weapons/Tenno/Swords/Skana/Skana.fbx", new Vector3( 0.2f, 0, -3 ) ) { HoldClip = Holds + "Sword/IdleNoble_anim.fbx" },
		new( "nikana", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/Swords/KatanaAndWakizashi/Katana", "/Lotus/Weapons/Tenno/Melee/Swords/KatanaAndWakizashi/Katana.fbx", new Vector3( 0.1f, 0, -3 ) ) { Scale = 0.8f, HoldClip = Holds + "Sword/IdleNoble_anim.fbx" },
		new( "scindo_prime", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/Axe/PrimeScindo/PrimeScindoWeapon", "/Lotus/Weapons/Tenno/Melee/Axe/PrimeScindo/PrimeScindo.fbx", new Vector3( -0.2f, 0, 0 ) ) { Scale = 1.2f, HoldClip = Holds + "Axe/IdleNoble_anim.fbx" },
		new( "fragor", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/Hammer/HammerWeapon", "/Lotus/Weapons/Tenno/Melee/Hammer/Hammer.fbx", Vector3.Zero ) { Scale = 1.1f, HoldClip = Holds + "Axe/IdleNoble_anim.fbx" },
		new( "galatine_prime", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/Swords/PrimeGalatine/PrimeGalatine", "/Lotus/Weapons/Tenno/Melee/Swords/PrimeGalatine/PrimeGalatine.fbx", Vector3.Zero ) { HoldClip = Holds + "Axe/IdleNobleGreatSword_anim.fbx" },
		new( "orthos_prime", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/Polearms/PrimePolearmWeapon", "/Lotus/Weapons/Tenno/Melee/Polearms/PolearmOne/PoleArmOne_skel.fbx", Vector3.Zero ) { HoldClip = Holds + "Staff/IdleNoble_anim.fbx" },
		new( "bo_prime", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/Staff/PrimeBo/PrimeBoWeapon", "/Lotus/Weapons/Tenno/Melee/Staff/PrimeBo/PrimeBo_skel.fbx", Vector3.Zero ) { HoldClip = Holds + "Staff/IdleNoble_anim.fbx" },
		new( "hate", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/Scythe/StalkerScytheWeapon", "/Lotus/Weapons/Tenno/Melee/Scythe/StalkerScythe.fbx", Vector3.Zero ) { Scale = 1.2f, HoldClip = Holds + "Axe/IdleNoble_anim.fbx" },
		new( "dual_skana", WeaponHost.Melee, "/Lotus/Weapons/Tenno/Melee/DualShortSword/DualShortSword", "/Lotus/Weapons/Tenno/Swords/Skana/SkanaShortest.fbx", new Vector3( 0, 0, -3 ) ) { OffHand = "/Lotus/Weapons/Tenno/Swords/Skana/SkanaShorter.fbx", HoldClip = Holds + "DualSword/IdleNoble_anim.fbx" },
	];

	public static void Register( MountContext context, WarframeMount mount )
	{
		foreach ( var weapon in All )
		{
			if ( mount.ModelHeaders.Contains( weapon.AssetPath ) ) WeaponBuilder.Register( context, mount, weapon );
			else Log.Warning( $"Skipping {weapon.Name}: the game no longer has {weapon.AssetPath}" );
		}
	}
}
