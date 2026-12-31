using IWEngine.WorldAtWar.Formats;
using Sandbox.Animation;

namespace IWEngine.WorldAtWar;

/// <summary>The weapons that need more than a trigger.</summary>
enum Special { None, Tesla, Flame }

/// <summary>A gun from the game: what it's made of, and the resources that come from it.</summary>
sealed partial class GunKind : IGunInfo
{
	/// <summary>
	/// Left out: what isn't a gun, guns that only differ in a stand that players can put them on, and the rifle that
	/// goes with the grenade launcher, which has the same name.
	/// </summary>
	static string[] Skipped => ["default_vehicle_weapon", "zombie_melee", "colt_dirty_harry", "fg42_bipod", "mg42_bipod", "30cal_bipod", "bar_bipod", "m1garand_gl"];
	/// <summary>These have the best numbers, as the later maps improved some guns.</summary>
	static string[] BestZones => ["nazi_zombie_factory", "nazi_zombie_sumpf", "nazi_zombie_asylum", "nazi_zombie_prototype"];
	/// <summary>What the game hands out when it can't find a gun.</summary>
	const string Placeholder = "defaultweapon";
	const string UpgradedSuffix = "_upgraded", ZombieMark = "zombie", TracerMaterial = "gfx_tracer";
	const int BulletType = 0, ProjectileType = 2, FlameType = 4, PistolClass = 4, GrenadeClass = 5, RocketClass = 6;
	/// <summary>First-person arms, whose bones all guns are held by. Everyone's arms have the same ones.</summary>
	public const string Arms = "viewmodel_usa_marine_arms";
	const string HandBone = "tag_weapon", KnifeBone = "tag_knife_attach", TorsoBone = "tag_torso";

	public ZoneWeapon Weapon { get; private init; }
	public string Id => Weapon.Name;
	public string Title { get; private init; }
	public Dictionary<GunAction, GunClip> Clips { get; private init; }
	/// <summary>Where the arms and gun go to look down the sights. It starts from where they are held at the hip.</summary>
	public Transform[] AimPath { get; private set; } = [];
	public BBox WorldBounds { get; private init; }
	public Transform WorldMuzzle { get; private init; }
	public GunTracer Tracer { get; private init; }

	public bool Upgraded => Weapon.Name.EndsWith( UpgradedSuffix );
	/// <summary>Only for the spawn menu, never a prize.</summary>
	public bool IsPlaceholder => Weapon.Name.StartsWith( Placeholder );
	public bool Launches => Weapon.Type == ProjectileType;
	public bool EjectsBrass => _view.Find( "tag_brass" ) >= 0;
	public bool IsRayGun => Weapon.Name.StartsWith( "ray_gun" );
	public Special Special => Weapon.Name.StartsWith( "tesla_gun" ) ? Special.Tesla : Weapon.Type == FlameType ? Special.Flame : Special.None;
	/// <summary>Has a page of its own in the spawn menu.</summary>
	public bool IsWonder => IsRayGun || Special != Special.None;
	/// <summary>It runs for as long as the trigger is held, until it gets too hot. It has no ammo.</summary>
	public bool Overheats => Special == Special.Flame;
	/// <summary>What it shoots drops like something that was thrown.</summary>
	public bool Lobs => Launches && !IsWonder && Weapon.Class != RocketClass;
	public Hold Hold => IsBlade ? Hold.Hands : IsGear ? Hold.Grenade : Weapon.Class == RocketClass ? Hold.Launcher : Weapon.Class == PistolClass ? Hold.Pistol : Hold.Rifle;
	bool IGunInfo.IsGrenade => IsGear && !IsBlade;
	bool IGunInfo.IsAutomatic => Weapon.FireType == 0;
	bool IGunInfo.IsBolt => Weapon.BoltAction;
	float IGunInfo.MoveScale => Weapon.MoveScale;
	string IGunInfo.WorldFlash => Weapon.WorldFlash;
	float IGunInfo.FlashTime => GunHit.FlashTime( this );
	string IGunInfo.WorldShell => Launches ? null : Weapon.WorldBrass;
	bool IGunInfo.HidesFlash => Effects.Has( Weapon.WorldFlash );
	// Nobody but players carries these, and Sandbox draws the middle of the screen
	Reticle IGunInfo.Reticle => default;
	GunNumbers IGunInfo.Numbers => default;

	GunSkeleton _view, _world;
	(string Zone, ZoneAnimation Animation) _aim;
	/// <summary>Where the first-person models are.</summary>
	Dictionary<string, (string Zone, ZoneModel Model)> _viewParts;
	ModelPiece[] _worldPieces;
	GameMount _host;
	readonly object _lock = new();
	ModelPiece[] _viewPieces;
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, AnimTrack[]> _tracks = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Whether players can hold it.</summary>
	public static bool IsGun( ZoneWeapon weapon ) => weapon.Type is BulletType or ProjectileType or FlameType && weapon.Class <= 9 && weapon.Class is not (7 or 8)
		&& weapon.ViewModel is not null && weapon.WorldModel is not null && !Skipped.Any( weapon.Name.StartsWith ) && (weapon.Class != GrenadeClass || weapon.Type == ProjectileType);

	/// <summary>Every gun there is, once. Most maps have the same ones, and some have them under other names.</summary>
	/// <param name="worldPieces">What their third-person models are made of.</param>
	public static GunKind[] All( GameMount host, List<(string Zone, ZoneWeapon Weapon)> weapons, Dictionary<string, (string Zone, ZoneModel Model)> models, Dictionary<string, ModelPiece[]> worldPieces,
		Dictionary<string, (string Zone, ZoneAnimation Animation)> animations, IReadOnlyDictionary<string, string> texts )
	{
		if ( !models.TryGetValue( Arms, out var arms ) ) return [];
		var tracer = host.FindMaterial( TracerMaterial ) is { } streak ? new GunTracer( streak.Name, 4 ) : null;
		string titleOf( ZoneWeapon weapon ) => weapon.Name.StartsWith( Placeholder ) ? "Default Weapon" : texts.GetValueOrDefault( weapon.Title ?? "" )?.Trim() is { Length: > 0 } title ? title : weapon.Name;
		var found = new List<GunKind>();
		foreach ( var group in weapons.GroupBy( x => (Title: titleOf( x.Weapon ), Better: x.Weapon.Name.EndsWith( UpgradedSuffix )) ) )
			foreach ( var (_, weapon) in group.OrderByDescending( x => x.Weapon.Name.Contains( ZombieMark ) ).ThenBy( x => Array.IndexOf( BestZones, x.Zone ) is >= 0 and var at ? at : BestZones.Length ) )
			{
				if ( !models.TryGetValue( weapon.ViewModel, out var view ) || !models.TryGetValue( weapon.WorldModel, out var world ) || !worldPieces.TryGetValue( weapon.WorldModel, out var pieces ) || pieces.Length == 0 ) continue;
				var clips = GunClip.FindAll( weapon, animations );
				if ( !clips.ContainsKey( GunAction.Idle ) || !clips.ContainsKey( GunAction.Fire ) ) continue;
				var skeleton = new GunSkeleton().Add( weapon.WorldModel, world.Model.Bones, null );
				found.Add( new()
				{
					_host = host,
					Weapon = weapon,
					Title = group.Key.Title,
					Clips = clips,
					_aim = GunClip.FindAim( weapon, animations ),
					Tracer = weapon.Type == BulletType ? tracer : null,
					_view = new GunSkeleton().Add( Arms, arms.Model.Bones, null ).Add( weapon.ViewModel, view.Model.Bones, HandBone ),
					_viewParts = new( StringComparer.OrdinalIgnoreCase ) { [Arms] = arms, [weapon.ViewModel] = view },
					_world = skeleton,
					_worldPieces = pieces,
					WorldBounds = BBox.FromBoxes( pieces.Select( x => x.Bounds ) ),
					WorldMuzzle = skeleton.PlaceOf( "tag_flash" )
				} );
				break;
			}
		return found.ToArray();
	}

	public string PrefabPath => $"entities/weapons/{(Upgraded ? "upgraded/" : IsGear ? "gear/" : "")}{Id}.prefab";
	string Path( string name ) => $"weapons/{Id}/{name}";
	string Url( string name, string extension ) => $"mount://{GameMount.Id}/{Path( name )}.{extension}";
	public string ViewModelPath => Url( "view", "vmdl" );
	public string WorldModelPath => Url( "world", "vmdl" );
	public string GraphPath => Url( "graph", "ag" );
	public string AmmoPath => Url( "ammo", "ammo" );
	public string IconPath => Url( "icon", "vtex" );
	public string ScopePath => Url( "scope", "vtex" );
	string SkeletonPath => Url( "skeleton", "skel" );

	public void Register( MountContext context )
	{
		context.Add( ResourceType.Model, Path( "view" ), new ViewLoader( this ) );
		context.Add( ResourceType.AnimationSkeleton, Path( "skeleton" ), new SkeletonLoader( this ) );
		var clips = Clips.Values.DistinctBy( x => x.Name ).ToArray();
		foreach ( var clip in clips ) context.Add( ResourceType.AnimationClip, Path( clip.Name ), new ClipLoader( this, clip ) );
		// The game goes straight into an action, but drifts back to rest
		context.Add( ResourceType.AnimationGraph, Path( "graph" ), new ClipGraph( SkeletonPath, clips.Select( x => (x.Name, Url( x.Name, "anim" )) ).ToArray(),
			name => clips.First( x => x.Name == name ).Loops ? 0.25f : 0.05f, PrepareClips ) );
		if ( IsPart ) return;
		context.Add( ResourceType.Model, Path( "world" ), new WorldLoader( this ) );
		context.Add( ResourceType.GameResource, $"{Path( "ammo" )}.ammo", new AmmoLoader( this ) );
		if ( Weapon.Icon is not null ) context.Add( ResourceType.Texture, Path( "icon" ), new ImageLoader( Weapon.Icon ) );
		if ( Weapon.Scope is not null ) context.Add( ResourceType.Texture, Path( "scope" ), new ImageLoader( Weapon.Scope ) );
		var prefab = new GunPrefab( this );
		// Sandbox lists everything with this tag on the game's page of its weapons
		if ( Gear != Gear.Fire ) prefab.Tags.Add( "weapon" );
		context.Add( ResourceType.PrefabFile, PrefabPath, prefab );
	}

	/// <summary>Load everything that the first-person view needs without holding up the game.</summary>
	public async Task<(Model Model, Graph Graph)> LoadViewAsync()
	{
		if ( ResourceLibrary.Get<Model>( ViewModelPath ) is null )
		{
			await GameTask.RunInThreadAsync( () => { foreach ( var piece in ReadView() ) _host.Materials.Prepare( piece.Material ); } );
			await GameTask.MainThread();
		}
		var graph = await ClipGraph.LoadPreparedAsync( GraphPath );
		return (await Model.LoadAsync( ViewModelPath ), graph);
	}

	public async Task<Model> LoadWorldAsync()
	{
		if ( ResourceLibrary.Get<Model>( WorldModelPath ) is null )
		{
			await GameTask.RunInThreadAsync( () => { foreach ( var piece in _worldPieces ) _host.Materials.Prepare( piece.Material ); } );
			await GameTask.MainThread();
		}
		return await Model.LoadAsync( WorldModelPath );
	}

	ModelPiece[] ReadView()
	{
		lock ( _lock )
			return _viewPieces ??= _view.Assemble( name =>
			{
				var (zone, model) = _viewParts[name];
				// The arms are a model of their own
				return (model.Bones, name == Arms ? [] : ModelPiece.Read( _host.GetZone( zone ), model ));
			}, Weapon.HiddenBones );
	}

	AnimTrack[] Tracks( string zone, ZoneAnimation animation ) => _tracks.GetOrAdd( animation.Name, _ => AnimReader.Read( _host.GetZone( zone ), animation ) );

	void PrepareClips()
	{
		foreach ( var clip in Clips.Values ) Tracks( clip.Zone, clip.Source );
		if ( _aim.Animation is null || Tracks( _aim.Zone, _aim.Animation ).FirstOrDefault( x => x.Bone.Equals( TorsoBone, StringComparison.OrdinalIgnoreCase ) ) is not { } torso ) return;

		// Everything hangs on this one bone, so moving the whole model does the same
		var back = _view.PlaceOf( TorsoBone ).ToLocal( global::Transform.Zero );
		AimPath = Enumerable.Range( 0, _aim.Animation.LastFrame + 1 ).Select( frame =>
		{
			var rotation = torso.RotationAt( frame );
			var position = torso.OffsetAt( frame );
			return new Transform( new Vector3( position.X, position.Y, position.Z ), new Rotation( rotation.X, rotation.Y, rotation.Z, rotation.W ) ).ToWorld( back );
		} ).ToArray();
	}

	sealed class WorldLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var pieces = gun._world.Assemble( _ => (gun._world.Bones, gun._worldPieces), gun.Weapon.HiddenBones );
			var builder = Model.Builder.WithName( Path );
			ModelShapes.AddBones( builder, gun._world.Bones.Places() );
			foreach ( var piece in pieces ) builder.AddMesh( piece.ToMesh( gun._host.Materials ) );
			ModelShapes.AddShape( builder, pieces );
			return builder.Create();
		}
	}

	sealed class ViewLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var builder = Model.Builder.WithName( Path );
			ModelShapes.AddBones( builder, gun._view.Bones.Places() );
			foreach ( var piece in gun.ReadView() ) builder.AddMesh( piece.ToMesh( gun._host.Materials ) );
			gun._viewPieces = null;
			return builder.Create();
		}
	}

	sealed class SkeletonLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildSkeleton( gun._view.Bones, Path );
	}

	sealed class ClipLoader( GunKind gun, GunClip clip ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildClip( gun._view.Bones, gun.SkeletonPath, clip.Source, gun.Tracks( clip.Zone, clip.Source ), true, Path );
	}

	sealed class AmmoLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load() => new BaseAmmoResource { Title = gun.Title, MaxReserve = Math.Max( gun.Weapon.MaxAmmo, gun.Weapon.StartAmmo ) };
	}

	sealed class ImageLoader( ZoneMaterial material ) : ResourceLoader<GameMount>
	{
		protected override object Load() => Host.Materials.LoadImage( material, Path );
	}
}
