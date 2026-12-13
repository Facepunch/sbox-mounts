using Sandbox;
using Sandbox.Mounting;
using System;
using System.Linq;
using UnrealEngine2.Base;
using UnrealEngine2.KillingFloor.Components;
using UnrealEngine2.KillingFloor.Weapons;

namespace UnrealEngine2.KillingFloor.Prefabs;

/// <summary>
/// The first-person model: KF's viewmodel mesh with its skins and generated graph, plus <see cref="KfViewModelHands"/>
/// to draw the s&amp;box arms over KF's arm and sleeve material slots.
/// </summary>
internal sealed class KfViewModelPrefab( WeaponInfo weapon, string graphPath ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var model = Model.Load( Host.Url( weapon.ViewMesh ) );
		var graph = Sandbox.Animation.Graph.Load( Host.Url( graphPath ) );
		if ( model is not { IsError: false } || graph is null ) return null;
		var skins = Host.ResolveMaterials( weapon.ViewSkins );

		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "View Model" );
			var stock = root.AddComponent<KfStockMaterials>();
			if ( weapon.LensSlot >= 0 ) stock.GlossySlots.Add( weapon.LensSlot );
			var renderer = root.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			ModelSkins.Apply( renderer, Host.Ident, skins, Host.ModelMaterial );
			renderer.UseAnimGraph = true;
			renderer.Animation.Graph = graph;
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			KfWeaponSockets.Attach( root.AddComponent<KfWeaponModel>(), renderer, weapon );
			root.AddComponent<AnimationSounds>();

			var hands = root.AddComponent<KfViewModelHands>();
			hands.Source = renderer;
			hands.ArmSlots = KfViewModelHands.FindArmSlots( model, weapon.SleeveSlot, skins );
		}
		return builder.Create();
	}
}

/// <summary>A KF projectile class: its static mesh (if any) and a <see cref="KfProjectile"/> with the class's defaults.</summary>
internal sealed class KfProjectilePrefab( ProjectileInfo projectile, bool flame ) : ResourceLoader<GameMount>
{
	/// <summary>KF effect prefabs (see <c>GameMount.RegisterEffect</c>): the trail it carries and the burst where it hits.</summary>
	public string TrailEffect { get; init; }
	public string ImpactEffect { get; init; }
	/// <summary>Extra damage tag (see <see cref="KfProjectile.DamageTag"/>).</summary>
	public string DamageTag { get; init; }

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, projectile.ClassName ) { NetworkMode = NetworkMode.Object };
			root.AddComponent<KfStockMaterials>();
			root.Tags.Add( "projectile" );
			if ( Host.ResolveModel( projectile.MeshPath ) is { } meshPath && Model.Load( Host.Url( meshPath ) ) is { IsError: false } model )
			{
				var renderer = root.AddComponent<ModelRenderer>();
				renderer.Model = model;
			}
			var component = root.AddComponent<KfProjectile>();
			float inches = Units.InchesPerUnit;
			component.Speed = projectile.Speed * inches;
			component.Falling = projectile.Falling;
			component.ArmDistance = projectile.ArmDistance * inches;
			component.Fuse = projectile.Fuse;
			// Flamethrower tendrils burn out quickly; the BlowerThrower's falling bile keeps its own LifeSpan.
			component.LifeSpan = flame && !projectile.Falling ? 0.6f : projectile.LifeSpan;
			component.Damage = projectile.Damage;
			component.ImpactDamage = projectile.ImpactDamage;
			component.DamageRadius = projectile.DamageRadius * inches;
			component.Heal = projectile.Heal;
			component.Penetrates = projectile.Penetrates;
			component.Burns = projectile.Burns;
			component.DamageTag = DamageTag;
			component.PushScale = projectile.Push;
			component.Bounces = projectile.Bounces;
			component.ProximityRadius = projectile.ProximityRadius * inches;
			component.ArmDelay = projectile.ArmDelay;
			component.Countdown = projectile.Countdown;
			component.BeepSound = KfSound.Get( Host, projectile.BeepSound );
			component.ExplosionSound = KfSound.Get( Host, projectile.ExplosionSound );
			if ( ImpactEffect is not null ) component.ImpactEffect = GameObject.GetPrefab( Host.Url( ImpactEffect ) );
			if ( TrailEffect is not null && GameObject.GetPrefab( Host.Url( TrailEffect ) ) is { } trail )
			{
				var copy = trail.Clone( new CloneConfig { Parent = root, StartEnabled = true, Transform = Transform.Zero } );
				copy.Name = "Trail";
				SpaceTrailByDistance( copy, component.Speed );
			}
		}
		return builder.Create();
	}

	/// <summary>Inches between trail puffs, however fast the projectile flies.</summary>
	const float TrailSpacing = 10;

	/// <summary>
	/// UE2 emitters spawn by time, so a fast shell's trail breaks up: the M79 grenade (5440 in/s) laid one smoke puff
	/// every few hundred inches and its tiny warhead was all but invisible. Trail layers also spawn by distance moved
	/// (<see cref="ParticleEmitter.RateOverDistance"/>), one puff every <see cref="TrailSpacing"/> inches, with room
	/// for the extra particles.
	/// </summary>
	static void SpaceTrailByDistance( GameObject trail, float speed )
	{
		foreach ( var emitter in trail.GetComponentsInChildren<ParticleEmitter>( true ) )
		{
			emitter.RateOverDistance = 100 / TrailSpacing;
			if ( emitter.GameObject.GetComponentInParent<ParticleEffect>( true ) is not { } effect ) continue;
			float life = MathF.Max( effect.Lifetime.ConstantA, effect.Lifetime.ConstantB );
			int needed = (int)(speed * life / TrailSpacing) + effect.MaxParticles;
			effect.MaxParticles = Math.Clamp( needed, effect.MaxParticles, 1000 );
		}
	}
}

/// <summary>
/// The inventory weapon: a <see cref="KfWeapon"/> configured from the catalog, its first- and third-person prefabs,
/// and KF's pickup static mesh for when it lies in the world.
/// </summary>
internal sealed class KfWeaponPrefab( WeaponInfo weapon, string viewPath, string worldPath, string ammoPath, string altAmmoPath,
	string primaryProjectile, string secondaryProjectile ) : ResourceLoader<GameMount>
{
	/// <summary>How the icon mesh is turned. The thumbnail camera looks at it side-on (<see cref="IconCamera"/>).</summary>
	static readonly Angles IconAngles = new( 0, 0, 0 );

	/// <summary>How far the thumbnail camera looks down on the gun, in degrees.</summary>
	const float IconPitch = 10;
	/// <summary>Space left around the gun in its thumbnail, as a fraction of its size (the engine's default is 0.1).</summary>
	const float IconPadding = 0.02f;
	/// <summary>
	/// The cubemap that lights the icon. The thumbnail camera's studio (key, fill and rim lights) leaves KF's matte
	/// materials dark, and extra lights in the prefab barely show on them; image-based light does. The engine's core
	/// <c>default.vtex</c> keeps contrast; its brighter <c>default2.vtex</c> (the older thumbnails' choice) washes them grey.
	/// </summary>
	const string IconCubemap = "textures/cubemaps/default.vtex";

	/// <summary>How far a dual pistol's second icon gun is shifted forward and up, as fractions of the gun's length and height.</summary>
	const float SecondGunForward = 0.3f, SecondGunUp = 0.3f;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", weapon.Title ).WithMetadata( "Group", Host.Title );
		var pickupPath = Host.Url( Host.ResolveModel( weapon.PickupMesh ) ?? Host.ResolveModel( weapon.WorldMesh ) );
		if ( pickupPath is not null ) builder.WithMetadata( "PreviewModel", pickupPath );
		float inches = Units.InchesPerUnit;
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, weapon.Title ) { NetworkMode = NetworkMode.Object };
			root.AddComponent<KfStockMaterials>();
			root.Tags.Add( "weapon" );
			var kf = root.AddComponent<KfWeapon>();
			kf.ClassName = weapon.ClassName;
			kf.DisplayName = weapon.Title;
			// KF's own weapon-select image for the inventory HUD (the client draws it; the server needs no texture).
			if ( !Application.IsDedicatedServer && Host.ResolveTexture( weapon.HudIcon ) is { } icon && Texture.Load( Host.Url( icon ) ) is { IsError: false } image )
				// Cut to the gun: the HUD fits the icon to its box, and KF's have the gun in a strip across a square.
				kf.DisplayIcon = Host.CropToOpaque( image ) ?? image;
			kf.PreferredSlot = weapon.Slot;
			kf.SlotOrder = weapon.SlotOrder;
			kf.HoldType = weapon.HoldType;
			if ( weapon.ThirdPersonAnimKey is { } key && key.StartsWith( "Idle_", StringComparison.OrdinalIgnoreCase ) ) kf.AnimSet = key[5..];
			kf.HasAimingMode = weapon.HasAimingMode;
			kf.HealAmount = weapon.HealAmount > 0 ? weapon.HealAmount : 20;
			// UE2: X forward, Y right, Z up. s&box: X forward, Y left, Z up.
			kf.ViewOffset = new Vector3( weapon.ViewOffset.x, -weapon.ViewOffset.y, weapon.ViewOffset.z ) * inches;
			kf.DisplayFov = weapon.DisplayFov;
			kf.IronSightFov = weapon.IronSightFov;
			kf.ZoomedDisplayFov = weapon.ZoomedDisplayFov;
			kf.ZoomTime = weapon.ZoomTime > 0 ? weapon.ZoomTime : 0.25f;
			if ( !Application.IsDedicatedServer && Host.ResolveMaterial( weapon.ScopeOverlayRef, "FinalBlend" ) is { } overlay
				&& Material.Load( Host.Url( overlay ) )?.GetTexture( "g_tColor" ) is { IsError: false } scope )
				kf.ScopeOverlay = scope;
			// UE2 pitch up and yaw right are positive; s&box pitch down and yaw left are.
			kf.ZoomInRotation = new Angles( -weapon.ZoomInRotation.pitch, -weapon.ZoomInRotation.yaw, weapon.ZoomInRotation.roll );
			// KF can't fire until the draw (SelectAnim) has played. Firing sooner also skipped the fire clip, which is
			// where the M79, crossbows and harpoon bomber show their reload.
			if ( weapon.ViewMesh is not null && Host.SequenceLength( Host.Url( weapon.ViewMesh ), weapon.SelectAnim ) is > 0 and var draw )
				kf.DeployTime = draw;
			kf.SelectSound = KfSound.Get( Host, weapon.SelectSound );
			kf.IdleSound = KfSound.Get( Host, weapon.IdleSound );
			kf.IdleVolume = weapon.IdleVolume;
			kf.Primary = Mode( weapon.Primary, primaryProjectile );
			kf.Secondary = Mode( weapon.Secondary, secondaryProjectile );
			kf.PrimaryDelay = weapon.Primary?.FireRate ?? 0.5f;
			kf.SecondaryDelay = weapon.Secondary?.FireRate ?? 0.5f;
			kf.PrimaryAutomatic = weapon.Primary?.Automatic ?? false;
			kf.SecondaryAutomatic = weapon.Secondary?.Automatic ?? false;
			kf.AttackSound = KfSound.Get( Host, weapon.Primary?.Sound );
			kf.DryFireSound = KfSound.Get( Host, weapon.Primary?.DrySound );

			bool usesAmmo = ammoPath is not null && weapon.Primary?.Kind is not (FireKind.Melee or FireKind.Heal or FireKind.Weld);
			kf.UsesAmmo = usesAmmo;
			if ( usesAmmo )
			{
				kf.PrimaryAmmoType = GameResource.Load<BaseAmmoResource>( Host.Url( ammoPath ) );
				// Thrown weapons and the pipe bomb are used straight from the reserve. So are the one-round weapons that
				// reload inside their fire animation, so the fire rate alone paces them and every round is in the gun, as
				// Postal 2's magazine-less weapons do (FirearmPrefab: UsesClips = false). Either their ReloadRate is next
				// to nothing (crossbow, buzzsaw bow, M79, Husk gun: 0.01 s), or their view mesh has no reload sequence
				// (M99, LAW: M99Fire and LAWFire's AllowFire check only the reserve, never the magazine). A separate
				// reload for those ran unseen after the fire clip, leaving the gun empty for seconds after it looked loaded.
				bool thrown = weapon.Primary?.Kind == FireKind.Throw || weapon.Primary?.Projectile?.ProximityRadius > 0;
				bool hasReloadClip = weapon.ViewMesh is not null && Host.HasSequence( Host.Url( weapon.ViewMesh ), weapon.ReloadAnim );
				bool reloadsInFireAnim = weapon.MagCapacity <= 1 && (weapon.ReloadTime < 0.1f || !hasReloadClip);
				kf.UsesClips = weapon.MagCapacity > 1 || (weapon.MagCapacity == 1 && !thrown && !reloadsInFireAnim);
				kf.AutoReload = true;
				kf.ClipMaxSize = Math.Max( weapon.MagCapacity, 1 );
				kf.StartingAmmo = Math.Max( weapon.InitialAmmo, weapon.MagCapacity );
				kf.ReloadTime = weapon.ReloadTime;
				kf.IncrementalReloading = weapon.IncrementalReload;
				// A one-round gun with its own reload clip reloads an empty gun: pulling the trigger again mid-reload
				// would cancel it and leave the clip playing with nothing loaded. KF can't interrupt it either.
				if ( kf.UsesClips && kf.ClipMaxSize == 1 ) kf.CanCancelReload = false;
			}
			if ( altAmmoPath is not null ) kf.SecondaryAmmoType = GameResource.Load<BaseAmmoResource>( Host.Url( altAmmoPath ) );
			// NPCs fight with guns and, as the Sandbox fists do, melee weapons (closing to the weapon's reach).
			kf.UsableByNpcs = weapon.Primary?.Kind is FireKind.Hitscan or FireKind.Pellets or FireKind.Melee;
			kf.Npc = NpcUsage( weapon.Primary );

			kf.ViewModelPrefab = GameObject.GetPrefab( Host.Url( viewPath ) );
			if ( worldPath is not null ) kf.WorldModelPrefab = GameObject.GetPrefab( Host.Url( worldPath ) );

			if ( pickupPath is not null && Model.Load( pickupPath ) is { IsError: false } model )
			{
				var renderer = root.AddComponent<ModelRenderer>();
				renderer.Model = model;
				// The Golden and Neon guns share the standard pickup mesh and recolour it with the pickup class's skins;
				// without a pickup mesh this is the third-person mesh, which takes the attachment's.
				bool ownMesh = Host.ResolveModel( weapon.PickupMesh ) is not null;
				ModelSkins.Apply( renderer, Host.Ident, Host.ResolveMaterials( ownMesh ? weapon.PickupSkins : weapon.WorldSkins ), Host.ModelMaterial );
				kf.PickupRenderer = renderer;
				var collider = root.AddComponent<BoxCollider>();
				collider.Center = model.Bounds.Center;
				collider.Scale = model.Bounds.Size;
				root.AddComponent<Rigidbody>();

				// The spawn-menu icon is the upright third-person mesh, side-on (KfSpawnMenuIcon); the pickup mesh stays
				// hidden until the weapon spawns, when KfWeapon shows it.
				if ( Host.ResolveModel( weapon.WorldMesh ) is { } worldMesh && Model.Load( Host.Url( worldMesh ) ) is { IsError: false } held )
				{
					renderer.Enabled = false;
					var iconObject = new GameObject( root, true, "SpawnMenuIcon" ) { LocalRotation = IconAngles };
					iconObject.AddComponent<KfSpawnMenuIcon>();
					var iconRenderer = iconObject.AddComponent<ModelRenderer>();
					iconRenderer.Model = held;
					ModelSkins.Apply( iconRenderer, Host.Ident, Host.ResolveMaterials( weapon.WorldSkins ), Host.ModelMaterial );
					// Dual pistols show a second gun behind the first, nudged forward and up so both read.
					if ( weapon.AltMuzzleBone is not null )
					{
						var second = new GameObject( iconObject, true, "SecondGun" ) { LocalPosition = SecondGunOffset( held.Bounds ) };
						var secondRenderer = second.AddComponent<ModelRenderer>();
						secondRenderer.Model = held;
						ModelSkins.Apply( secondRenderer, Host.Ident, Host.ResolveMaterials( weapon.WorldSkins ), Host.ModelMaterial );
					}
					IconCamera( iconObject, held.Bounds );
					IconLighting( iconObject, held.Bounds );
					// Kept out of the thumbnail's framing, which fits every enabled collider too; KfWeapon turns it on.
					collider.Enabled = false;
					kf.PickupCollider = collider;
				}
			}
		}
		return builder.Create();

		// A ThumbnailCamera (as Sandbox's own weapons have) fits the thumbnail to the gun. The engine's default framing
		// fits a sphere around the whole prefab, which leaves long guns small. It looks square onto the gun's side, the
		// side the default 45-degree camera showed: the mesh's longest flat axis is the barrel.
		static void IconCamera( GameObject icon, BBox bounds )
		{
			bool alongX = bounds.Size.x >= bounds.Size.y;
			var camera = new GameObject( icon, true, "ThumbnailCamera" ) { LocalRotation = new Angles( IconPitch, alongX ? -90 : 180, 0 ) };
			var thumbnail = camera.AddComponent<ThumbnailCamera>();
			thumbnail.FitToBounds = true;
			thumbnail.Padding = IconPadding;
		}

		// Light for the thumbnail: a cubemap for image-based light (see IconCubemap). It's a child of the icon, so a spawned
		// weapon (which removes the icon) never carries it, and the spawn menu's placement preview draws only model renderers.
		static void IconLighting( GameObject icon, BBox bounds )
		{
			var envmap = new GameObject( icon, true, "ThumbnailLight" ).AddComponent<EnvmapProbe>();
			envmap.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
			envmap.Texture = Texture.Load( IconCubemap );
			envmap.Bounds = BBox.FromPositionAndSize( bounds.Center, bounds.Size.Length * 2 );
		}

		// Where a dual pistol's second icon gun sits: away from the camera (it looks at the +Y side of a gun lying along
		// X, or the +X side of one along Y), a third of the gun's length forward and a third of its height up.
		static Vector3 SecondGunOffset( BBox bounds )
		{
			var size = bounds.Size;
			bool alongX = size.x >= size.y;
			float forward = (alongX ? size.x : size.y) * SecondGunForward, up = size.z * SecondGunUp;
			float back = (alongX ? size.y : size.x) * 1.5f;
			// The barrel's direction along its axis: the muzzle end is the one farther from the grip at the origin.
			float sign = (alongX ? bounds.Center.x : bounds.Center.y) >= 0 ? 1 : -1;
			return alongX ? new Vector3( forward * sign, -back, up ) : new Vector3( -back, forward * sign, up );
		}

		// How NPCs fight with it: shotguns close up with single shots, automatics in longer bursts (ranges in Unreal units).
		static BaseCombatWeapon.NpcUsage NpcUsage( FireInfo fire ) => fire switch
		{
			// The NPC measures to the target's centre; the swing reaches its body, a Zed's radius (about 26 units) nearer.
			{ Kind: FireKind.Melee } => new() { MaxRange = Units.Inches( MathF.Max( fire.Range, 70 ) + 26 ), BurstMin = 1, BurstMax = 2, RestMin = 0.3f, RestMax = 0.6f, SpreadScale = 1 },
			{ Kind: FireKind.Pellets } => new() { MaxRange = Units.Inches( 1500 ), BurstMin = 1, BurstMax = 2, RestMin = 0.5f, RestMax = 1.0f, SpreadScale = 1.5f },
			{ Automatic: true } => new() { MaxRange = Units.Inches( 3500 ), BurstMin = 3, BurstMax = 8, RestMin = 0.3f, RestMax = 0.7f, SpreadScale = 2f },
			_ => new() { MaxRange = Units.Inches( 3000 ), BurstMin = 2, BurstMax = 4, RestMin = 0.4f, RestMax = 0.9f, SpreadScale = 2f },
		};

		KfFireMode Mode( FireInfo fire, string projectile )
		{
			if ( fire is null ) return null;
			return new KfFireMode
			{
				Kind = fire.Kind,
				FireRate = fire.FireRate,
				DamageMin = fire.DamageMin,
				DamageMax = fire.DamageMax,
				SpreadDegrees = fire.SpreadDegrees,
				Pellets = fire.Pellets,
				AmmoPerFire = fire.AmmoPerFire,
				Automatic = fire.Automatic,
				Range = fire.Range * inches,
				HitDelay = fire.HitDelay,
				MuzzleFlash = fire.MuzzleFlash,
				Sound = KfSound.Get( Host, fire.Sound ),
				Continuous = fire.Continuous,
				StartSound = KfSound.Get( Host, fire.StartSound ),
				LoopSound = KfSound.Get( Host, fire.LoopSound ),
				EndSound = KfSound.Get( Host, fire.EndSound ),
				ExtraDamage = fire.ExtraDamage,
				Burns = fire.Burns,
				Projectile = projectile is null ? null : GameObject.GetPrefab( Host.Url( projectile ) ),
				UsesSecondaryAmmo = fire.UsesSecondaryAmmo,
				MaxChargeTime = fire.MaxChargeTime,
				WeakProjectile = fire.WeakProjectile is { } weak ? GameObject.GetPrefab( Host.Url( GameMount.ProjectilePath( weak ) ) ) : null,
				StrongProjectile = fire.StrongProjectile is { } strong ? GameObject.GetPrefab( Host.Url( GameMount.ProjectilePath( strong ) ) ) : null,
				ChargeSound = KfSound.Get( Host, fire.ChargeSound ),
				ChargedSound = KfSound.Get( Host, fire.ChargedSound ),
			};
		}
	}
}

/// <summary>A KF ammunition class as an s&amp;box ammo type (reserve shared by every weapon that uses the class).</summary>
internal sealed class KfAmmo( string title, int maxAmmo ) : ResourceLoader<GameMount>
{
	protected override object Load() => new BaseAmmoResource { Title = title, MaxReserve = Math.Max( maxAmmo, 1 ) };
}

/// <summary>
/// Sound events for mounted samples. Prefabs can only reference registered resources, so every sample a weapon uses
/// gets a <c>.sound</c> event next to it (<c>sounds/Pkg/Name.vsnd</c> has <c>sounds/Pkg/Name.sound</c>), registered in
/// <see cref="GameMount"/>.RegisterGameplay.
/// </summary>
internal sealed class KfSound( string samplePath ) : ResourceLoader<GameMount>
{
	// sounds/Package/[Group/]Name.vsnd back to Package.Name.
	static string SampleRef( string samplePath )
	{
		var parts = System.IO.Path.ChangeExtension( samplePath, null ).Split( '/' );
		return parts.Length < 3 ? samplePath : $"{parts[1]}.{parts[^1]}";
	}

	public static string EventPath( string samplePath ) => samplePath is null ? null : System.IO.Path.ChangeExtension( samplePath, ".sound" );

	// GameResource.Load, not ResourceLibrary.Get: the latter only returns events something has already loaded.
	public static SoundEvent Get( GameMount host, string samplePath ) =>
		samplePath is null ? null : GameResource.Load<SoundEvent>( host.Url( EventPath( samplePath ) ) );

	protected override object Load()
	{
		var sound = new SoundEvent { Volume = 1, Distance = 2048 };
		// The server needs the event so clients can resolve their local sample.
		if ( !Application.IsHeadless )
		{
			// SoundFile.Load never returns null, even for a missing file, so check the mount registered the sample.
			if ( Host.Exists( samplePath ) && SoundFile.Load( Host.Url( samplePath ) ) is { } sample ) sound.Sounds = [sample];
			// A SoundGroup or ProceduralSound (all Zed voices): the event picks one of its samples at random, as KF does.
			else if ( Host.SoundGroupSamples( samplePath ) is { Length: > 0 } members )
				sound.Sounds = [.. members.Select( m => SoundFile.Load( Host.Url( m + ".vsnd" ) ) ).Where( s => s is not null )];
			// A plain sample referenced without its group (KF_ChainsawSnd.Chainsaw_Idle1 is in IdleBase).
			else if ( Host.FindIgnoringGroup( SampleRef( samplePath ), ResourceType.Sound, "sounds" ) is { } moved )
				sound.Sounds = [SoundFile.Load( Host.Url( moved ) )];
			if ( sound.Sounds is not { Count: > 0 } ) return null;
		}
		return sound;
	}
}

/// <summary>
/// The third-person model: KF's attachment mesh, attached by the holder to its <c>hold_r</c> bone. The player's
/// own animations come from the weapon's <see cref="BaseCombatWeapon.HoldType"/>.
/// </summary>
internal sealed class KfWorldModelPrefab( WeaponInfo weapon, Transform placement ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var model = Model.Load( Host.Url( weapon.WorldMesh ) );
		if ( model is not { IsError: false } ) return null;
		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, "World Model" );
			root.AddComponent<KfStockMaterials>();
			var visual = new GameObject( root, true, "Mesh" ) { LocalTransform = placement };
			var renderer = visual.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			ModelSkins.Apply( renderer, Host.Ident, Host.ResolveMaterials( weapon.WorldSkins ), Host.ModelMaterial );
			// Third-person meshes have a single "tip" and "ShellPort", even for dual pistols.
			KfWeaponSockets.Attach( root.AddComponent<KfWeaponModel>(), renderer, weapon, thirdPerson: true );
		}
		return builder.Create();
	}
}

/// <summary>
/// Finds the KF bones a weapon model shoots from and assigns them to its <see cref="KfWeaponModel"/>, so tracers,
/// muzzle flashes and brass leave the gun rather than the middle of the screen.
/// </summary>
internal static class KfWeaponSockets
{
	public static void Attach( KfWeaponModel model, SkinnedModelRenderer renderer, WeaponInfo weapon, bool thirdPerson = false )
	{
		model.Renderer = renderer;
		bool dual = IsDual( weapon, thirdPerson );
		model.RightMuzzle = Muzzle( FindBone( renderer.Model, MuzzleBones( weapon, left: false ) ), left: false );
		model.LeftMuzzle = dual ? Muzzle( FindBone( renderer.Model, MuzzleBones( weapon, left: true ) ), left: true ) : null;
		model.RightShellEject = thirdPerson ? Socket( renderer, "Shell Eject", "ShellPort", "Shell_eject" )
			: dual ? Socket( renderer, "Shell Eject", "Shell_eject_right", weapon.Primary?.ShellBone, "Shell_eject" )
			: Socket( renderer, "Shell Eject", weapon.Primary?.ShellBone, "Shell_eject", "ShellPort" );
		model.LeftShellEject = dual ? Socket( renderer, "Shell Eject Left", "Shell_eject_left" ) : null;
		model.SetSide( false );
		// KF's own brass and flash emitters aren't converted, so only the engine's tracer and flash are drawn.
		if ( model.RightShellEject is null ) model.EjectBrass = null;

		// The muzzle itself: on KF's muzzle bone.
		GameObject Muzzle( BoneCollection.Bone bone, bool left )
		{
			if ( bone is null ) return null;
			var muzzle = new GameObject( renderer.GameObject, true, left ? "Muzzle Left" : "Muzzle" );
			var placement = muzzle.AddComponent<KfMuzzle>();
			placement.Renderer = renderer;
			placement.Bone = bone.Name;
			placement.Place();
			return muzzle;
		}
	}

	/// <summary>Whether this model has a second (left) gun: dual pistols in first person. Third-person meshes have one "tip".</summary>
	public static bool IsDual( WeaponInfo weapon, bool thirdPerson ) => !thirdPerson && weapon.AltMuzzleBone is not null;

	/// <summary>
	/// The bone names a muzzle is looked for under, in order. The BoomStick has no "tip": its fire class names
	/// Tip_Right/Tip_Left (MuzzleBoneRight) instead of FlashBoneName.
	/// </summary>
	public static string[] MuzzleBones( WeaponInfo weapon, bool left ) =>
		left ? [weapon.AltMuzzleBone] : [weapon.MuzzleBone, "tip", "Tip_Right", "Tip01"];

	/// <summary>The first of these bone names the model has (case-insensitive), or null.</summary>
	public static BoneCollection.Bone FindBone( Model model, params string[] names )
	{
		var bones = model.Bones.AllBones;
		foreach ( var name in names )
		{
			if ( string.IsNullOrEmpty( name ) ) continue;
			if ( bones.FirstOrDefault( b => b.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ) is { } bone ) return bone;
		}
		return null;
	}

	/// <summary>
	/// A <see cref="KfBoneSocket"/> on the first of these bone names the model has (case-insensitive), or null. Not a
	/// bone object: those land in the wrong place once the view model is squashed (see <see cref="KfBoneSocket"/>).
	/// </summary>
	static GameObject Socket( SkinnedModelRenderer renderer, string name, params string[] bones )
	{
		if ( FindBone( renderer.Model, bones ) is not { } bone ) return null;
		var go = new GameObject( renderer.GameObject, true, name );
		var socket = go.AddComponent<KfBoneSocket>();
		socket.Renderer = renderer;
		socket.Bone = bone.Name;
		socket.Place();
		return go;
	}
}
