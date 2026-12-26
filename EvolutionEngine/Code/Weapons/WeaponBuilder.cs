using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>Makes the models and prefabs of a weapon.</summary>
internal static class WeaponBuilder
{
	const float InchesPerMeter = 39.37008f;

	/// <summary>Attacks multiply the damage of a melee weapon up to six times, so with all of it no enemy would live long enough for a combo.</summary>
	const float MeleeDamage = 0.25f;

	/// <summary>The engine throws shells forward and to the right of the ejection port, so it faces right and a bit up like those of the Sandbox game.</summary>
	static readonly Rotation EjectionDirection = new Angles( -30, -90, 0 );

	public static void Register( MountContext context, WarframeMount mount, WeaponDefinition weapon )
	{
		// Without its magazine a gun can still be used, while a missing file would stop its models from loading.
		if ( weapon.Magazine is { } separate && !mount.ModelHeaders.Contains( separate.AssetPath ) ) weapon = weapon with { Magazine = null };
		if ( weapon.OffHand is { } second && !mount.ModelHeaders.Contains( second ) ) weapon = weapon with { OffHand = null };

		// Weapons with bones are melee weapons that unfold, and their models are unfolded.
		bool hasBones = weapon.AssetPath.EndsWith( "_skel.fbx", StringComparison.Ordinal );
		context.Add( ResourceType.Model, weapon.ModelPath, hasBones ? new SkinnedModelLoader( weapon.AssetPath ) { Flags = ResourceFlags.DeveloperOnly } : new ModelLoader( weapon.AssetPath, weapon.Parts is null ? null : ( part, _ ) => weapon.Shows( part ) )
		{
			Placement = Transform.Zero.WithScale( weapon.Scale ),
			// A pair lies crossed on the ground.
			Attachment = weapon.OffHand is { } pair ? (pair, new Transform( new Vector3( 1.5f, 0, 0 ), Rotation.FromRoll( 25 ) )) : weapon.Magazine,
			Flags = ResourceFlags.DeveloperOnly
		} );
		context.Add( ResourceType.Model, $"{weapon.ModelPath}_frame", hasBones ? new SkinnedModelLoader( weapon.AssetPath ) { Flags = ResourceFlags.DeveloperOnly } : Piece( weapon.MovingPieces.Length == 0 && weapon.Parts is null ? null : weapon.IsFixed ) );
		foreach ( var (bone, filter) in weapon.MovingPieces ) context.Add( ResourceType.Model, $"{weapon.ModelPath}_{bone}", Piece( filter ) );
		if ( weapon.Magazine is { } magazine )
			context.Add( ResourceType.Model, $"{weapon.ModelPath}_magazine", new ModelLoader( magazine.AssetPath ) { Placement = magazine.Placement, Flags = ResourceFlags.DeveloperOnly } );

		if ( weapon.OffHand is { } offHand )
			context.Add( ResourceType.Model, $"{weapon.ModelPath}_offhand", new ModelLoader( offHand ) { Flags = ResourceFlags.DeveloperOnly } );

		var host = weapon.Host.Prefab;
		if ( !weapon.IsMelee ) context.Add( ResourceType.PrefabFile, weapon.ViewPath, Part( $"{host}_vm.prefab", ( root, _ ) => BuildViewModel( root, mount, weapon ) ) );
		context.Add( ResourceType.PrefabFile, weapon.WorldPath, Part( $"{host}_wm.prefab", ( root, _ ) => BuildWorldModel( root, mount, weapon ) ) );
		if ( !weapon.IsMelee ) context.Add( ResourceType.PrefabFile, weapon.TracerPath, Part( "prefabs/effects/default_tracer.prefab", ( root, _ ) => BuildTracer( root, weapon ) ) );
		if ( weapon.Host == WeaponHost.Launcher )
			context.Add( ResourceType.PrefabFile, weapon.ProjectilePath, Part( $"{host}_projectile.prefab", ( root, _ ) => BuildProjectile( root, mount, weapon ) ) );

		var loader = new WeaponPrefabLoader( $"{host}.prefab", ( root, _ ) => BuildWeapon( root, mount, weapon ) )
		{
			TitleSource = _ => TitleOf( mount, weapon ),
			PreviewModel = ModelUrl( mount, weapon )
		};
		// The Sandbox game lists prefabs with this tag in its spawn menu.
		loader.Tags.Add( "weapon" );
		context.Add( ResourceType.PrefabFile, weapon.WeaponPath, loader );

		ModelLoader Piece( Func<int, Vector3, bool> filter ) => new( weapon.AssetPath, filter ) { FilterByPiece = !weapon.FilterByTriangle, Placement = Transform.Zero.WithScale( weapon.Scale ), Flags = ResourceFlags.DeveloperOnly };
		static WeaponPrefabLoader Part( string basePrefab, Action<GameObject, WarframeMount> build ) => new( basePrefab, build ) { Flags = ResourceFlags.DeveloperOnly };
	}

	static string ModelUrl( WarframeMount mount, WeaponDefinition weapon, string suffix = "" ) => $"mount://{mount.Ident}/{weapon.ModelPath}{suffix}.vmdl";
	static Model LoadModel( WarframeMount mount, WeaponDefinition weapon, string suffix = "" ) => Model.Load( ModelUrl( mount, weapon, suffix ) );
	static GameObject LoadPrefab( WarframeMount mount, string path ) => GameObject.GetPrefab( $"mount://{mount.Ident}/{path}" );

	/// <summary>The game's own name for the weapon. Without it, the path's lex_prime becomes Lex Prime.</summary>
	static string TitleOf( WarframeMount mount, WeaponDefinition weapon )
		=> mount.FindText( new WeaponStats( mount.PackagesBin, weapon.GamePath ).NameTag )
			?? string.Join( ' ', weapon.Name.Split( '_' ).Select( x => char.ToUpperInvariant( x[0] ) + x[1..] ) );

	static void BuildWeapon( GameObject root, WarframeMount mount, WeaponDefinition weapon )
	{
		root.Name = weapon.Name;
		var stats = new WeaponStats( mount.PackagesBin, weapon.GamePath );
		var component = weapon.IsMelee ? AddMelee( root, weapon ) : root.GetComponent<BaseCombatWeapon>( true );
		component.DisplayName = TitleOf( mount, weapon );
		component.DisplayIcon = Texture.Load( $"thumb:{ModelUrl( mount, weapon )}" );
		component.ViewModelPrefab = weapon.IsMelee ? null : LoadPrefab( mount, weapon.ViewPath );
		component.WorldModelPrefab = LoadPrefab( mount, weapon.WorldPath );
		if ( component is WarframeMelee melee ) SetMeleeStats( melee, stats, mount, weapon );
		else SetGunStats( component, stats, weapon );
		if ( !weapon.IsMelee )
		{
			AddSounds( root, component, weapon );
			root.AddComponent<GunEffects>().GamePath = weapon.GamePath;
		}
		root.AddComponent<WeaponElement>().GamePath = weapon.GamePath;
		if ( weapon.Host == WeaponHost.Launcher ) SetLauncherStats( component, stats, LoadPrefab( mount, weapon.ProjectilePath ) );

		var model = LoadModel( mount, weapon );
		root.GetComponent<ModelCollider>( true ).Model = model;
		SwapModel( root.GetComponentInChildren<BaseWeaponModel>( true ), model, mount, weapon );
	}

	static void SetGunStats( BaseCombatWeapon component, WeaponStats stats, WeaponDefinition weapon )
	{
		component.ClipMaxSize = stats.ClipSize;
		// Large magazines need more than the host's reserve to be filled a few times.
		component.StartingAmmo = Math.Max( component.StartingAmmo, stats.ClipSize * 3 );
		// The Sandbox game's shotgun always loads shell by shell, so a whole reload is spread over the shells.
		component.ReloadTime = component.IncrementalReloading && !stats.LoadsShells ? stats.ReloadTime / stats.ClipSize : stats.ReloadTime;
		component.PrimaryDelay = stats.FireDelay;
		component.PrimaryAutomatic = stats.Automatic;

		var ballistics = component.Ballistics;
		ballistics.Damage = stats.Damage;
		ballistics.Range = stats.Range * InchesPerMeter;
		if ( stats.Pellets > 1 && ballistics.Pellets == 1 )
		{
			// These are the numbers of the Sandbox game's shotgun, as the host's spread is meant for single bullets.
			ballistics.SpreadBase = new Vector2( 3, 3 );
			ballistics.SpreadGrowth = new Vector2( 2, 2 );
			ballistics.SpreadRecovery = 0.8f;
		}
		ballistics.Pellets = stats.Pellets;
		component.Ballistics = ballistics;

		// This belongs to the Sandbox game's own weapon class, which a mount can't reference.
		if ( weapon.Host.HasIronSights ) Game.TypeLibrary.SetProperty( component, "AimOffset", weapon.AimOffset );
	}

	static void AddSounds( GameObject root, BaseCombatWeapon component, WeaponDefinition weapon )
	{
		component.AttackSound = null;
		// The game's snipers have no bolt to pull.
		if ( weapon.Host == WeaponHost.Sniper ) Clear( component, "BoltPullSound" );
		root.AddComponent<GunSounds>().GamePath = weapon.GamePath;
	}

	/// <summary>The game's effects take the place of the host's. Guns that don't throw out shells in the game, such as revolvers, don't do it here either.</summary>
	static void SetEffects( BaseWeaponModel weaponModel, WarframeMount mount, WeaponDefinition weapon )
	{
		if ( weapon.IsMelee ) return;
		var effects = new WeaponEffects( mount.PackagesBin, weapon.GamePath );
		if ( effects.Shot.Length > 0 ) (weaponModel.MuzzleEffect, weaponModel.EjectBrass) = (null, null);
		if ( weapon.Host != WeaponHost.Launcher ) weaponModel.TracerEffect = LoadPrefab( mount, weapon.TracerPath );
	}

	static void BuildTracer( GameObject root, WeaponDefinition weapon )
	{
		root.Name = $"{weapon.Name}_tracer";
		root.NetworkMode = NetworkMode.Never;
		foreach ( var component in root.Components.GetAll().ToArray() ) component.Destroy();
		root.AddComponent<GunShot>().GamePath = weapon.GamePath;
	}

	static void SetLauncherStats( BaseCombatWeapon component, WeaponStats stats, GameObject projectile )
	{
		Game.TypeLibrary.SetProperty( component, "ProjectilePrefab", projectile );
		Game.TypeLibrary.SetProperty( component, "ProjectileSpeed", stats.ProjectileSpeed * InchesPerMeter );
		// Steering is something the host's rockets do. This can still be turned on with the right mouse button.
		Game.TypeLibrary.SetProperty( component, "IsTrackedAim", false );
	}

	/// <summary>The Sandbox game's crowbar only has one swing, so its class makes place for one with the game's attacks.</summary>
	static WarframeMelee AddMelee( GameObject root, WeaponDefinition weapon )
	{
		var crowbar = root.GetComponent<BaseCombatWeapon>( true );
		var melee = root.AddComponent<WarframeMelee>();
		melee.GamePath = weapon.GamePath;
		melee.HoldType = crowbar.HoldType;
		melee.Handedness = crowbar.Handedness;
		melee.HoldBone = crowbar.HoldBone;
		melee.AttackDamageTags = crowbar.AttackDamageTags;
		melee.DeployTime = crowbar.DeployTime;
		melee.UsesAmmo = false;
		// The Sandbox game doesn't let NPCs use melee weapons, but can't tell that a mounted one is.
		melee.UsableByNpcs = false;
		melee.Dropped = root.GetComponentInChildren<BaseWeaponModel>( true ).GameObject;
		crowbar.Destroy();
		return melee;
	}

	static void SetMeleeStats( WarframeMelee melee, WeaponStats stats, WarframeMount mount, WeaponDefinition weapon )
	{
		melee.Damage = stats.Damage * MeleeDamage;
		melee.AttackSpeed = 1 / stats.FireDelay;
		var bounds = LoadModel( mount, weapon, "_frame" ).Bounds;
		(melee.BladeTop, melee.BladeBottom) = (bounds.Maxs.z, bounds.Mins.z);
		melee.HoldClip = weapon.HoldClip;
		if ( weapon.OffHand is not null ) melee.OffHand = LoadModel( mount, weapon, "_offhand" );
	}

	static void BuildProjectile( GameObject root, WarframeMount mount, WeaponDefinition weapon )
	{
		root.Name = $"{weapon.Name}_projectile";
		var stats = new WeaponStats( mount.PackagesBin, weapon.GamePath );
		var projectile = root.Components.GetAll().First( x => x.GetType().Name == "RpgProjectile" );
		Game.TypeLibrary.SetProperty( projectile, "ExplosionDamage", stats.ExplosionDamage );
		Game.TypeLibrary.SetProperty( projectile, "ExplosionRadius", stats.ExplosionRadius * InchesPerMeter );
		root.GetComponent<Rigidbody>( true ).Gravity = stats.ProjectileFalls;
		// Those of a rocket.
		Clear( projectile, "LoopingSound" );
		foreach ( var sound in root.GetComponentsInChildren<SoundPointComponent>( true ).ToArray() )
		{
			sound.StopSound();
			sound.Destroy();
		}
		if ( new WeaponEffects( mount.PackagesBin, weapon.GamePath ).Projectile is { } effects )
		{
			var explosion = root.AddComponent<ExplosionSound>();
			(explosion.SoundPath, explosion.EffectPath) = (stats.ExplosionSound, effects.DieEffect);
			(explosion.WeaponPath, explosion.Radius) = (weapon.GamePath, stats.ExplosionRadius * InchesPerMeter);
			if ( effects.Trail.Length > 0 )
			{
				// Those of the host's rocket engine.
				foreach ( var part in root.GetAllObjects( false ).Where( x => x.Name is "Smoke" or "Point Light" or "trail_rpg" ).ToArray() ) part.Destroy();
				root.AddComponent<ProjectileTrail>().GamePath = weapon.GamePath;
			}
		}
		if ( stats.ProjectileModel is not { } path || !mount.ModelHeaders.Contains( path ) ) return;
		var renderer = root.GetComponentInChildren<ModelRenderer>( true );
		renderer.Model = Model.Load( $"mount://{mount.Ident}{path}.vmdl" );
		renderer.LocalScale = stats.ProjectileScale;
	}

	static void BuildWorldModel( GameObject root, WarframeMount mount, WeaponDefinition weapon )
	{
		root.Name = $"{weapon.Name}_wm";
		var weaponModel = root.GetComponent<BaseWeaponModel>( true );
		// The crowbar's world model has nothing assigned.
		weaponModel.Renderer ??= root.GetComponentInChildren<SkinnedModelRenderer>( true );
		var place = weaponModel.Renderer.LocalTransform.ToWorld( weapon.OnWorldModel );
		weaponModel.Renderer.LocalTransform = place.WithScale( 1 );
		SwapModel( weaponModel, LoadModel( mount, weapon ), mount, weapon );
	}

	static void SwapModel( BaseWeaponModel weaponModel, Model model, WarframeMount mount, WeaponDefinition weapon )
	{
		var renderer = weaponModel.Renderer;
		renderer.CreateAttachments = false;
		renderer.CreateBoneObjects = false;
		renderer.Model = model;
		AddPoints( weaponModel, renderer.GameObject, weapon );
		SetEffects( weaponModel, mount, weapon );
	}

	/// <summary>The host stays as an invisible skeleton for the hands, with the pieces of the weapon attached to its bones.</summary>
	static void BuildViewModel( GameObject root, WarframeMount mount, WeaponDefinition weapon )
	{
		root.Name = $"{weapon.Name}_vm";
		var weaponModel = root.GetComponent<BaseWeaponModel>( true );
		var skeleton = weaponModel.Renderer;
		// Its options stay as they are, because addons that replace the hands copy them.
		skeleton.BodyGroups = 0;

		var frame = Attach( "weapon_root", "frame" );
		foreach ( var (bone, _) in weapon.MovingPieces ) Attach( bone, bone );
		if ( weapon.Magazine is not null ) Attach( "magazine", "magazine" );
		AddPoints( weaponModel, frame, weapon );
		SetEffects( weaponModel, mount, weapon );
		RemoveSounds( weaponModel );
		if ( weapon.LeftHand != Vector3.Zero )
		{
			var support = root.AddComponent<GunSupport>();
			(support.Skeleton, support.Shift) = (skeleton, weapon.LeftHand);
		}

		GameObject Attach( string bone, string piece )
		{
			var parent = skeleton.GameObject.GetAllObjects( false ).First( x => x.Name == bone );
			var child = new GameObject( parent, true, $"{weapon.Name}_{piece}" )
			{
				LocalTransform = skeleton.Model.GetBoneTransform( bone ).ToLocal( weapon.OnViewModel )
			};
			var renderer = child.AddComponent<ModelRenderer>();
			renderer.Model = LoadModel( mount, weapon, $"_{piece}" );
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			renderer.RenderOptions.Game = false;
			renderer.RenderOptions.Overlay = true;
			return child;
		}
	}

	/// <summary>SetProperty leaves a property as it is when it gets null.</summary>
	static void Clear( Component component, string property ) => Game.TypeLibrary.GetType( component.GetType() ).GetProperty( property )?.SetValue( component, null );

	/// <summary>The host's sounds, which GunSounds has others for.</summary>
	static void RemoveSounds( BaseWeaponModel weaponModel )
	{
		weaponModel.DeploySound = null;
		foreach ( var list in new[] { "ReloadSoundEvents", "IncrementalReloadSoundEvents", "IncrementalReloadStartSounds", "IncrementalReloadFinishSounds" } )
			(Game.TypeLibrary.GetPropertyValue( weaponModel, list ) as System.Collections.IList)?.Clear();
	}

	static void AddPoints( BaseWeaponModel weaponModel, GameObject parent, WeaponDefinition weapon )
	{
		if ( weapon.IsMelee ) return;
		weaponModel.MuzzleGameObject = AddPoint( "muzzle", weapon.Muzzle );
		weaponModel.ShellEjectGameObject = AddPoint( "eject", weapon.EjectionPort );
		weaponModel.ShellEjectGameObject.LocalRotation = EjectionDirection;

		GameObject AddPoint( string name, Vector3 position ) => new( parent, true, $"{weapon.Name}_{name}" ) { LocalPosition = position };
	}
}
