using Sandbox.Animation;

namespace Quake;

internal sealed class GunPrefab( string game, Gun definition ) : EntityPrefab( game, definition.WorldModel, definition.Title )
{
	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		if ( definition == Gun.Axe && name == "axe.vmdl" )
		{
			type = ResourceType.Model;
			var baseGame = GameDirectory.StartsWith( "rerelease/", System.StringComparison.OrdinalIgnoreCase ) ? "rerelease/id1" : "id1";
			// Pick the blade on the Ranger's first pose. Its shaft and blade form one mesh island.
			return new AliasModel( baseGame, "progs/player.mdl", new Vector3( 24.3f, 6, 19.1f ) );
		}
		type = ResourceType.PrefabFile;
		return name == "view.prefab" || name == "held.prefab" ? new Presentation( GameDirectory, definition, name == "view.prefab" ) : null;
	}

	protected override void Build( GameObject go, Model model, string path )
	{
		go.Tags.Add( "nocollide_props" );
		var pickup = new GameObject( go, true, "Pickup model" ).AddComponent<ModelRenderer>();
		pickup.Model = model;
		var solid = go.AddComponent<BoxCollider>();
		solid.Center = model.Bounds.Center;
		solid.Scale = model.Bounds.Size;
		BoxPickupPrefab.AddTrigger( go, Vector3.Up * 28 );
		go.AddComponent<Rigidbody>();
		Weapon gun;
		if ( definition.IsNailgun )
		{
			var nailgun = go.AddComponent<Nailgun>();
			nailgun.Super = definition == Gun.SuperNail || definition == Gun.SuperLavaNail;
			nailgun.Lava = definition.IsLavaNail;
			if ( nailgun.Super )
			{
				nailgun.SingleShot = Host.SoundEvent( GameDirectory, Gun.Nail.AttackSample );
				nailgun.DoubleShot = Host.SoundEvent( GameDirectory, definition.AttackSample );
			}
			nailgun.Ricochets = Nail.RicochetSounds( Host, GameDirectory );
			nailgun.Spike = LoadModel( nailgun.Lava ? "lspike" : "spike" );
			if ( nailgun.Super ) nailgun.SuperSpike = nailgun.Lava ? nailgun.Spike : LoadModel( "s_spike" );
			nailgun.HoldType = WeaponHolds.Rifle;
			gun = nailgun;
		}
		else if ( definition == Gun.Grenade || definition == Gun.Rocket || definition == Gun.MultiRocket || definition == Gun.MultiGrenade || definition == Gun.Proximity )
		{
			var launcher = definition == Gun.MultiRocket ? go.AddComponent<Mods.Rogue.MultiRocketLauncher>() : definition == Gun.MultiGrenade ? go.AddComponent<Mods.Rogue.MultiGrenadeLauncher>() : definition == Gun.Proximity ? go.AddComponent<Mods.Hipnotic.ProximityGun>() : go.AddComponent<Launcher>();
			launcher.Grenade = definition == Gun.Grenade || definition == Gun.MultiGrenade || definition == Gun.Proximity;
			launcher.Missile = LoadModel( definition == Gun.MultiRocket ? "rockup" : definition == Gun.MultiGrenade ? "mervup" : definition == Gun.Proximity ? "proxbomb" : launcher.Grenade ? "grenade" : "missile" );
			if ( launcher is Mods.Hipnotic.ProximityGun prox ) prox.Warning = Host.AssetPath( GameDirectory, "sound/hipweap/proxwarn.wav", "vsnd" );
			if ( launcher is Mods.Rogue.MultiGrenadeLauncher cluster ) cluster.Colors = PaletteBurst.Colors( Host.GetPalette( GameDirectory ), 230, 5 );
			if ( launcher is Mods.Rogue.MultiRocketLauncher multi ) multi.MultiplayerMissile = LoadModel( "rockup_d" );
			launcher.ExplosionSound = Host.AssetPath( GameDirectory, "sound/weapons/r_exp3.wav", "vsnd" );
			launcher.ExplosionSprite = Host.AssetPath( GameDirectory, "progs/s_explod.spr", "sprite" );
			if ( launcher.Grenade ) launcher.BounceSound = Host.AssetPath( GameDirectory, "sound/weapons/bounce.wav", "vsnd" );
			launcher.HoldType = WeaponHolds.Shoulder;
			gun = launcher;
		}
		else if ( definition == Gun.Laser )
		{
			var laser = go.AddComponent<Mods.Hipnotic.LaserCannon>();
			laser.Bolt = LoadModel( "lasrspik" );
			laser.Ricochet = Host.AssetPath( GameDirectory, "sound/hipweap/laserric.wav", "vsnd" );
			laser.Impact = Host.AssetPath( GameDirectory, "sound/enforcer/enfstop.wav", "vsnd" );
			laser.HoldType = WeaponHolds.Rifle;
			gun = laser;
		}
		else if ( definition == Gun.Plasma )
		{
			var plasma = go.AddComponent<Mods.Rogue.PlasmaGun>();
			plasma.Bolt = Model.Load( Host.AssetPath( GameDirectory, definition.ProjectileModel, "vmdl" ) );
			plasma.Colors = PaletteBurst.Colors( Host.GetPalette( GameDirectory ), 244, 4 );
			plasma.Impact = Host.AssetPath( GameDirectory, "sound/plasma/explode.wav", "vsnd" );
			plasma.Arc = LoadModel( "bolt2" );
			plasma.ArcSound = Host.AssetPath( GameDirectory, "sound/weapons/lhit.wav", "vsnd" );
			plasma.Flight = Host.AssetPath( GameDirectory, "sound/plasma/flight.wav", "vsnd" );
			plasma.HoldType = WeaponHolds.Rifle;
			gun = plasma;
		}
		else if ( definition == Gun.Lightning )
		{
			var lightning = go.AddComponent<Thunderbolt>();
			lightning.Bolt = LoadModel( "bolt2" );
			lightning.PulseSound = Host.AssetPath( GameDirectory, "sound/weapons/lhit.wav", "vsnd" );
			lightning.HoldType = WeaponHolds.Rifle;
			gun = lightning;
		}
		else if ( definition == Gun.Mjolnir )
		{
			var hammer = go.AddComponent<Mods.Hipnotic.Mjolnir>();
			hammer.HoldType = WeaponHolds.Melee;
			hammer.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
			hammer.WallSound = Host.AssetPath( GameDirectory, definition.AttackSample, "vsnd" );
			hammer.MissSound = Host.AssetPath( GameDirectory, "sound/knight/sword1.wav", "vsnd" );
			hammer.StrikeSound = Host.AssetPath( GameDirectory, "sound/hipweap/mjolslap.wav", "vsnd" );
			hammer.ShockSound = Host.AssetPath( GameDirectory, "sound/hipweap/mjolhit.wav", "vsnd" );
			hammer.Bolt = LoadModel( "bolt2" );
			gun = hammer;
		}
		else if ( definition == Gun.Axe )
		{
			var axe = go.AddComponent<Axe>();
			axe.HoldType = WeaponHolds.Melee;
			axe.Handedness = BaseCombatWeapon.WeaponHandedness.Right;
			axe.WallSound = Host.AssetPath( GameDirectory, "sound/player/axhit2.wav", "vsnd" );
			gun = axe;
		}
		else
		{
			var shotgun = go.AddComponent<Shotgun>();
			shotgun.DoubleBarreled = definition == Gun.Double;
			shotgun.SingleShot = Host.SoundEvent( GameDirectory, Gun.Shotgun.AttackSample );
			if ( shotgun.DoubleBarreled ) shotgun.DoubleShot = Host.SoundEvent( GameDirectory, definition.AttackSample );
			shotgun.HoldType = WeaponHolds.Shotgun;
			gun = shotgun;
		}
		gun.PickupRenderer = pickup;
		gun.Charset = Host.HudPicture( GameDirectory, "conchars" );
		gun.DisplayName = definition.Title;
		gun.PreferredSlot = (int)definition.Bucket;
		gun.DisplayIcon = LoadIcon();
		gun.ViewModelPrefab = GameObject.GetPrefab( $"{Path}/view.prefab" );
		gun.WorldModelPrefab = GameObject.GetPrefab( $"{Path}/held.prefab" );
		gun.UsesAmmo = definition.Ammo is not null;
		if ( gun.UsesAmmo ) gun.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( $"mount://{Host.Ident}/ammo/{definition.Ammo}.ammo" );
		gun.UsesClips = false;
		gun.StartingAmmo = definition.Rounds;
		gun.DeployTime = 0;
		gun.PrimaryDelay = definition.Delay;
		if ( gun is not (Shotgun or Nailgun { Super: true }) && definition != Gun.Mjolnir )
			gun.AttackSound = Host.SoundEvent( GameDirectory, definition.AttackSample );
	}

	private Texture LoadIcon()
	{
		var wheel = $"gfx/weapons/{definition.WheelIcon}_2.lmp";
		var path = Host.AssetPath( GameDirectory, wheel, "vtex" ) ?? Host.AssetPath( $"rerelease/{System.IO.Path.GetFileName( GameDirectory )}", wheel, "vtex" );
		if ( path is not null && Texture.Load( path, false ) is { IsError: false } texture ) return texture;
		return definition.Icon is { } icon ? Host.HudPicture( GameDirectory, icon.StartsWith( "r_" ) ? icon : $"inv2_{icon}" ) : null;
	}

	private Model LoadModel( string name ) => Host.AssetPath( GameDirectory, $"progs/{name}.mdl", "vmdl" ) is { } path ? Model.Load( path ) : null;

	private sealed class Presentation( string game, Gun definition, bool view ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			bool axe = definition == Gun.Axe;
			var path = !view && axe ? $"{Parent.Path}/axe.vmdl" : Host.AssetPath( game, view ? definition.ViewModel : definition.WorldModel, "vmdl" );
			Graph enhanced = null;
			if ( view && game.Equals( "rerelease/id1", System.StringComparison.OrdinalIgnoreCase ) )
			{
				var mesh = Host.AssetPath( game, $"progs/{definition.View}.md5mesh", "vmdl" );
				if ( mesh is not null && Graph.Load( $"{mesh}/frames.ag" ) is { IsValid: true } graph )
				{
					enhanced = graph;
					path = mesh;
				}
			}
			if ( path is null || Model.Load( path ) is not { IsError: false } model ) return null;
			var builder = new PrefabBuilder().WithName( Path );
			using ( builder.Scope() )
			{
				Game.ActiveScene.Enabled = false;
				var go = new GameObject( true, view ? "View model" : "Held model" );
				var visual = go;
				if ( !view )
				{
					var rotation = axe ? Rotation.LookAt( new Vector3( 0.29f, 0.62f, 0.73f ) ).Inverse : Rotation.Identity;
					visual = new GameObject( go, true, "Model" ) { LocalPosition = rotation * -definition.Grip, LocalRotation = rotation };
				}
				var renderer = visual.AddComponent<SkinnedModelRenderer>();
				renderer.Model = model;
				if ( view )
				{
					renderer.RenderOptions.Game = false;
					renderer.RenderOptions.Overlay = true;
					renderer.UseAnimGraph = true;
					renderer.Animation.Graph = enhanced ?? Graph.Load( $"{path}/0-{definition.LastViewFrame}.frames.ag" );
				}
				BaseWeaponModel presentation = view && axe ? go.AddComponent<AxeView>() : view && definition.CycleFrames > 0 ? go.AddComponent<CyclingWeaponView>() : view ? go.AddComponent<FiringWeaponView>() : go.AddComponent<BaseWeaponModel>();
				if ( presentation is FiringWeaponView swing ) swing.FrameCount = axe ? 4 : definition.LastViewFrame;
				if ( presentation is CyclingWeaponView cycle )
				{
					cycle.Frames = definition.CycleFrames;
					cycle.FrameStride = definition.FrameStride;
				}
				presentation.Renderer = renderer;
				presentation.TracerEffect = null;
			}
			return builder.Create();
		}
	}
}
