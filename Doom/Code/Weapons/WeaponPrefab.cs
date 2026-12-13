using Doom.Wad;

namespace Doom;

partial class ThingPrefabLoader
{
	private Weapon AddWeapon( GameObject go )
	{
		if ( type.Id is StarterWeapon.Pistol or StarterWeapon.Fist )
		{
			var starter = go.AddComponent<StarterWeapon>();
			bool pistol = type.Id == StarterWeapon.Pistol;
			Configure( starter, pistol ? "Pistol" : "Fist", pistol ? "pistol" : "punch", pistol ? 1 : 0,
				pistol ? AmmoSlot.Bullets : null, pistol ? 14 : 17, pistol ? "DSPISTOL" : "DSPUNCH", 1 );
			if ( !pistol )
			{
				starter.Ballistics = new() { Range = 64 * Host.UnitScale, Radius = 0, Force = 0, Damage = 20, Pellets = 1 };
				starter.AttackDamageTags = ["melee", "blunt"];
			}
			starter.Frames = LoadFrames( pistol ? ["PISGA0", "PISGB0", "PISGC0", "PISFA0"] : ["PUNGA0", "PUNGB0", "PUNGC0", "PUNGD0"] );
			return starter;
		}
		if ( type.Id == 2003 )
			return AddLauncher<RocketLauncher>( go, "Rocket Launcher", "rpg", 4, AmmoSlot.Rockets, 20, "DSRLAUNC", Projectile.Rocket,
				["MISGA0", "MISGB0", "MISFA0", "MISFB0", "MISFC0", "MISFD0"] );
		if ( AddLegacyWeapon( go ) is { } replacement ) return replacement;
		if ( type.Id == 2004 )
			return AddLauncher<PlasmaRifle>( go, "Plasma Rifle", "rifle", 5, AmmoSlot.Cells, 3, "DSPLASMA", Projectile.Plasma,
				["PLSGA0", "PLSGB0", "PLSFA0", "PLSFB0"] );
		if ( type.Id == 2006 )
			return AddLauncher<Bfg9000>( go, "BFG9000", "rpg", 6, AmmoSlot.Cells, 40, "DSBFG", Projectile.BfgBall,
				["BFGGA0", "BFGGB0", "BFGFA0", "BFGFB0"] );
		if ( type.Id == 2005 )
		{
			var saw = go.AddComponent<Chainsaw>();
			Configure( saw, "Chainsaw", "holditem", 0, null, 8, "DSSAWFUL", 1 );
			saw.Ballistics = new() { Range = 64 * Host.UnitScale, Radius = 0, Force = 0, Damage = 20, Pellets = 1 };
			saw.AttackDamageTags = ["melee", "slash"];
			saw.StartSound = LoadSound( "DSSAWUP" );
			saw.IdleSound = LoadSound( "DSSAWIDL" );
			saw.ContactSound = LoadSound( "DSSAWHIT" );
			saw.Frames = LoadFrames( ["SAWGA0", "SAWGB0", "SAWGC0", "SAWGD0"] );
			return saw;
		}
		if ( type.Id == 2002 )
		{
			var chain = go.AddComponent<Chaingun>();
			Configure( chain, "Chaingun", "rifle", 3, AmmoSlot.Bullets, 8, "DSPISTOL", 1 );
			chain.Frames = LoadFrames( ["CHGGA0", "CHGGB0", "CHGFA0", "CHGFB0"] );
			return chain;
		}

		var weapon = go.AddComponent<Shotgun>();
		weapon.DoubleBarrel = type.Id == 82;
		Configure( weapon, weapon.DoubleBarrel ? "Super Shotgun" : "Shotgun", "shotgun", 2, AmmoSlot.Shells,
			weapon.DoubleBarrel ? 51 : 37, weapon.DoubleBarrel ? "DSDSHTGN" : "DSSHOTGN", weapon.DoubleBarrel ? 20 : 7 );
		if ( weapon.DoubleBarrel )
		{
			weapon.OpenSound = LoadSound( "DSDBOPN" );
			weapon.LoadSound = LoadSound( "DSDBLOAD" );
			weapon.CloseSound = LoadSound( "DSDBCLS" );
		}
		string[] names = weapon.DoubleBarrel
			? [.. "ABCDEFGHIJ".Select( frame => $"SHT2{frame}0" )]
			: [ "SHTGA0", "SHTGB0", "SHTGC0", "SHTGD0", "SHTFA0", "SHTFB0" ];
		weapon.Frames = LoadFrames( names );
		return weapon;
	}

	private T AddLauncher<T>( GameObject go, string title, string hold, int slot, AmmoSlot? ammo, int tics, string sound,
		ThingType projectile, string[] frames ) where T : ProjectileWeapon, new()
	{
		var weapon = go.AddComponent<T>();
		Configure( weapon, title, hold, slot, ammo, tics, sound, 1 );
		weapon.PrimaryAutomatic = true;
		weapon.ProjectilePath = Host.ThingPrefab( stack, projectile.Id );
		weapon.Frames = LoadFrames( frames );
		return weapon;
	}

	private void Configure( Weapon weapon, string title, string hold, int slot, AmmoSlot? ammo, int tics, string sound, int pellets )
	{
		weapon.DisplayName = title;
		if ( Host.CrosshairPath is { } reticle && !stack.Wads[^1].Name.StartsWith( "local/", System.StringComparison.Ordinal ) )
			weapon.CrosshairTexture = Texture.Load( reticle, false );
		weapon.HoldType = hold;
		weapon.PreferredSlot = slot;
		weapon.UsesClips = false;
		weapon.UsesAmmo = ammo is not null;
		if ( ammo is { } ammoSlot )
		{
			var pool = stack.Ammo[(int)ammoSlot];
			weapon.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( Host.Url( pool.Path ) );
			weapon.PickupAmmo = type.Id == StarterWeapon.Pistol ? stack.Patch.InitialBullets : (int)System.Math.Min( int.MaxValue, 2L * pool.Clip );
		}
		weapon.ThingId = type.Id;
		if ( Weapon.IsPickup( type.Id ) ) weapon.PickupSound = LoadSound( "DSWPNUP" );
		weapon.PrimaryDelay = tics / 35f;
		weapon.FireSound = LoadSound( sound );
		weapon.Ballistics = new() { Range = 2048 * Host.UnitScale, Radius = 0, Force = 0, Pellets = pellets, Damage = 15 };
	}

	private Weapon.Frame[] LoadFrames( string[] names ) =>
		names.Select( name =>
		{
			foreach ( var wad in stack.Wads )
				if ( wad.Sprites.Get( name ) is { } patch )
					return new Weapon.Frame( Host.Url( GameMount.SpritePath( wad.Name, name ), "vtex" ), new Vector2( patch.LeftOffset, patch.TopOffset ) );
			return default;
		} ).ToArray();
}
