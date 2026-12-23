namespace Marathon;

/// <summary>
/// Builds a spawnable weapon prefab for one gun-shaped gear model: the weapon itself (a
/// <see cref="MarathonWeapon"/> with a collider and rigidbody, so it can lie in the world and be
/// picked up), plus its first-person view model and its third-person world model prefabs.
/// Tagged "weapon", the sandbox lists it in the spawn menu's weapons tab.
/// </summary>
internal sealed class WeaponPrefabLoader( uint modelHash, uint slot, float length, string name = null, int variant = 1 ) : ResourceLoader<MarathonMount>
{
	/// <summary>Stats for a model nobody has matched to a named weapon yet, by size class.</summary>
	static WeaponCatalog.Stats Fallback( float length ) => length switch
	{
		< 20 => new( "Pistol", 22, 375, 1.4f, 25, 12, false, 1, 1.5f ),
		< 27 => new( "Submachine Gun", 12, 850, 1.9f, 20, 30, true, 1, 2f ),
		< 37 => new( "Assault Rifle", 17, 545, 2.4f, 50, 24, true, 1, 2f ),
		_ => new( "Sniper Rifle", 75, 75, 3.0f, 175, 5, false, 1, 6f ),
	};

	static string HoldFor( string cls ) => cls is "Pistol" ? "pistol" : "rifle";

	/// <summary>Hotbar bucket (0-based): sidearms, close range, rifles, long range.</summary>
	static int SlotFor( string cls ) => cls switch
	{
		"Pistol" => 1,
		"SMG" or "Submachine Gun" or "Shotgun" => 2,
		"Precision Rifle" or "Sniper Rifle" or "Railgun" => 4,
		_ => 3,
	};

	readonly GunRecord record = GunRecord.For( name );
	readonly WeaponCatalog.Stats stats = name is not null && WeaponCatalog.Weapons.TryGetValue( name, out var known ) ? known : Fallback( length );

	/// <summary>Skins are numbered with two digits, so that they sort in order.</summary>
	internal string Title => name is null ? $"Unidentified {stats.Class} {modelHash:x8}" : variant > 1 ? $"{name} ({variant:00})" : name;
	Formats.TigerSkeleton skeleton;
	Dictionary<uint, Formats.GunMarkers.Marker> markers;

	protected override object Load()
	{
		if ( record is not null )
		{
			skeleton = Formats.TigerSkeleton.Read( Host.ReadTag( record.Skeleton ) );
			markers = Host.Markers( record );
		}
		// Everything that takes long, for all its models together.
		Host.PrepareModels( [(modelHash, 0, 0, null), .. (record?.Attachments ?? []).Select( a => (a.Model, 0, 0u, (uint?)null) )] );
		var modelPath = $"mount://marathon/weapons/{slot:x8}/{modelHash:x8}.vmdl";
		var model = Model.Load( modelPath );
		if ( model is null || model.IsError )
		{
			Log.Warning( $"Marathon: {Path}: model {modelPath} didn't load" );
			return null;
		}

		var title = Title;

		var viewModel = BuildViewModel( model );
		var worldModel = BuildWorldModel( model );

		var builder = new Sandbox.Mounting.PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "PreviewModel", modelPath ) // its icon is then drawn without starting a whole scene
			.WithMetadata( "Group", name is null ? "Marathon (unidentified)" : $"Marathon {stats.Class}" );

		using ( builder.Scope() )
		{
			var root = new GameObject( true, title );

			var collider = root.Components.Create<BoxCollider>();
			collider.Center = model.Bounds.Center;
			collider.Scale = model.Bounds.Size;
			root.Components.Create<Rigidbody>();

			var renderer = root.Components.Create<SkinnedModelRenderer>();
			renderer.Model = model;
			AddParts( root, renderer );

			var weapon = root.Components.Create<MarathonWeapon>();
			weapon.WeaponClass = stats.Class;
			weapon.WeaponName = name;
			weapon.DisplayName = name ?? $"{stats.Class} {modelHash:x8}";
			weapon.GearModel = $"{modelHash:x8}";
			weapon.HoldType = HoldFor( stats.Class );
			weapon.HoldBone = "hold_r";
			weapon.PrimaryDelay = 60f / stats.Rpm;
			weapon.PrimaryAutomatic = stats.Automatic;
			weapon.UsesAmmo = true;
			weapon.UsesClips = true;
			weapon.ClipMaxSize = stats.Magazine;
			weapon.StartingAmmo = stats.Magazine * 5;
			weapon.ReloadTime = stats.Reload;
			weapon.DeployTime = record?.EquipTime ?? 0.3f;
			if ( record?.Arms.Enter > 0 )
			{
				// Loaded a round at a time: the published time is for one round.
				weapon.IncrementalReloading = true;
				weapon.ReloadStartTime = Host.Clip( record.Arms.Enter )?.Duration ?? 0;
			}
			weapon.PreferredSlot = SlotFor( stats.Class );
			weapon.AutoReload = true;
			weapon.PrimaryAmmoType = ResourceLibrary.Get<BaseAmmoResource>( "ammo/rifle.ammo" );
			// Marathon's own sounds, played by MarathonWeapon.
			weapon.AttackSound = null;
			weapon.DryFireSound = null;
			weapon.Ballistics = new BaseCombatWeapon.BallisticConfig
			{
				Damage = stats.Damage,
				Pellets = stats.Pellets,
				// Effective range in metres → inches, doubled so shots still land a bit past it.
				Range = name == Disinjector.Name ? Disinjector.BeamRange * 39.37f : MathF.Max( stats.Range * 39.37f * 2f, 1024f ),
				Radius = 1,
				Force = 300,
				// Marathon's hipfire figure is a cone in degrees; the engine's spread is a half-angle.
				SpreadBase = new Vector2( stats.Spread * 0.5f, stats.Spread * 0.5f ),
				SpreadGrowth = new Vector2( stats.Automatic ? 1.2f : 2f, stats.Automatic ? 1.2f : 2f ),
				SpreadRecovery = 0.25f,
			};
			weapon.ViewModelPrefab = viewModel is null ? null : SceneUtility.GetPrefabScene( viewModel );
			weapon.WorldModelPrefab = worldModel is null ? null : SceneUtility.GetPrefabScene( worldModel );
		}

		var prefab = builder.Create();
		Host.TrackPrefab( prefab );
		return prefab;
	}

	/// <summary>The gun as someone else holds it, for an enemy's hand.</summary>
	internal GameObject AddGun( GameObject parent )
	{
		if ( record is not null )
		{
			skeleton ??= Formats.TigerSkeleton.Read( Host.ReadTag( record.Skeleton ) );
			markers ??= Host.Markers( record );
		}
		var model = Model.Load( $"mount://marathon/weapons/{slot:x8}/{modelHash:x8}.vmdl" );
		if ( model is null || model.IsError ) return null;
		var root = new GameObject( parent, true, "gun" );
		AddWeaponModel( root, new GameObject( root, true, "model" ), model );
		return root;
	}

	/// <summary>First-person model: the gun and the runner's arms, both moved by Marathon's clips.</summary>
	PrefabFile BuildViewModel( Model model )
	{
		var builder = new Sandbox.Mounting.PrefabBuilder().WithName( $"{Path}_vm" );
		using ( builder.Scope() )
		{
			// The root is placed at the camera each frame; see MarathonWeapon.
			var root = new GameObject( true, "viewmodel" );
			var gun = new GameObject( root, true, "gun" );
			AddWeaponModel( root, gun, model );
			if ( record is not null && Model.Load( $"mount://marathon/{MarathonMount.ArmsPath}.vmdl" ) is { IsError: false } armsModel )
			{
				var arms = new GameObject( root, true, "arms" ).Components.Create<SkinnedModelRenderer>();
				arms.Model = armsModel;
				arms.RenderType = ModelRenderer.ShadowRenderType.Off;
			}
		}
		var prefab = builder.Create();
		Host.TrackPrefab( prefab );
		return prefab;
	}

	/// <summary>Third-person model, attached to the holder's right hand bone.</summary>
	PrefabFile BuildWorldModel( Model model )
	{
		var builder = new Sandbox.Mounting.PrefabBuilder().WithName( $"{Path}_wm" );
		using ( builder.Scope() )
		{
			var root = new GameObject( true, "worldmodel" );
			var gun = new GameObject( root, true, "gun" );
			AddWeaponModel( root, gun, model );
		}
		var prefab = builder.Create();
		Host.TrackPrefab( prefab );
		return prefab;
	}

	/// <summary>Renderer plus the weapon-model markup that places muzzle flashes, tracers and casings.</summary>
	void AddWeaponModel( GameObject root, GameObject gun, Model model )
	{
		var renderer = gun.Components.Create<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		AddParts( gun, renderer );

		var muzzle = new GameObject( gun, true, "muzzle" );
		muzzle.LocalTransform = Muzzle( model );

		var weaponModel = root.Components.Create<BaseWeaponModel>();
		weaponModel.Renderer = renderer;
		weaponModel.MuzzleGameObject = muzzle;
		if ( Rest( Socket.Ejection ) is { } eject )
		{
			weaponModel.ShellEjectGameObject = new GameObject( gun, true, "eject" );
			weaponModel.ShellEjectGameObject.LocalTransform = eject;
		}
	}

	Transform? Rest( uint socket ) => record is null ? null : Game.GunRig.RestMarker( skeleton, markers, socket );

	/// <summary>The gun's default attachments on their mounting points, and the rig that moves them and the gun's parts.</summary>
	void AddParts( GameObject gun, SkinnedModelRenderer renderer )
	{
		if ( record is null || skeleton is null ) return;
		foreach ( var (socket, model) in record.Attachments )
		{
			if ( Rest( socket ) is not { } at || Host.GearModel( model ) is not { IsError: false } loaded ) continue;
			var part = new GameObject( gun, true, Game.GunRig.AttachmentName( socket ) );
			part.LocalTransform = at;
			var r = part.Components.Create<ModelRenderer>();
			r.Model = loaded;
			r.RenderType = renderer.RenderType;
		}
		var rig = gun.Components.Create<Game.GunRig>();
		rig.Weapon = name;
		rig.Renderer = renderer;
	}

	/// <summary>The front of whatever sits furthest out: the muzzle device, else the barrel, else the gun itself.</summary>
	Transform Muzzle( Model model )
	{
		var b = model.Bounds;
		var tip = Rest( Socket.PrimaryFire ) ?? Rest( Socket.Muzzle ) ?? Rest( Socket.Barrel )
			?? new Transform( new Vector3( b.Maxs.x, b.Center.y, b.Center.z + b.Size.z * 0.25f ) );
		float x = MathF.Max( tip.Position.x, b.Maxs.x );
		foreach ( var (socket, part) in record?.Attachments ?? [] )
			if ( socket is Socket.Barrel or Socket.Muzzle && Rest( socket ) is { } at && Host.GearModel( part ) is { IsError: false } m )
				x = MathF.Max( x, at.Position.x + m.Bounds.Maxs.x );
		return new Transform( tip.Position.WithX( x ) );
	}
}
