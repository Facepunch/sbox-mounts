using IWEngine.CallOfDuty4.Formats;
using Sandbox.Animation;

namespace IWEngine.CallOfDuty4;

/// <summary>What sort of thing a gun is.</summary>
enum GunSort { None, Guns, Attachments, Launchers, Grenades, Knives }

/// <summary>A gun from the game: what it's made of, and the resources that come from it.</summary>
sealed partial class GunKind : IGunInfo
{
	/// <summary>Launchers that only the campaign has, with names in case the game's texts have none.</summary>
	static Dictionary<string, string> GuestNames => new()
	{
		["at4"] = "AT4",
		["javelin"] = "FGM-148 Javelin",
		["stinger"] = "FIM-92 Stinger",
		["m14_scoped_woodland"] = "M21 Woodland",
		["m14_scoped_silencer_woodland"] = "M21 Ghillie",
		["m4m203_silencer_reflex"] = "M4 SOPMOD",
		["m203_m4_silencer_reflex"] = "M203"
	};
	/// <summary>What the ends of the names stand for.</summary>
	static Dictionary<string, string> Extras => new() { ["acog"] = "ACOG Scope", ["reflex"] = "Red Dot Sight", ["silencer"] = "Silencer", ["gl"] = "Grenade Launcher", ["grip"] = "Grip" };
	const string TracerMaterial = "gfx_tracer", Multiplayer = "_mp";
	const int BulletType = 0, ProjectileType = 2, GrenadeClass = 5, RocketClass = 6, AltInventory = 3;
	/// <summary>Versions of a gun with a look of their own, and the gun they are made of.</summary>
	static Dictionary<string, string> Variants => new()
	{
		["m14_scoped_woodland"] = "m21_mp",
		["m14_scoped_silencer_woodland"] = "m21_mp",
		["m4m203_silencer_reflex"] = "m4_mp"
	};
	/// <summary>The gun that this is a special version of, or null.</summary>
	public static string BaseOf( string name ) => name is null ? null : Variants.GetValueOrDefault( name );
	public static string[] VariantsOf( string name ) => Variants.Where( x => x.Value == name ).Select( x => x.Key ).ToArray();
	/// <summary>First-person arms, whose bones all guns are held by.</summary>
	public const string Arms = "viewmodel_base_viewhands";
	/// <summary>What the knife is called here when it's by itself.</summary>
	public const string KnifeId = "knife";
	const string HandBone = "tag_weapon", KnifeBone = "tag_knife_attach";
	/// <summary>One of these moves to bring the sights in front of the eye.</summary>
	static string[] AimBones => ["tag_ads", "tag_torso"];

	public ZoneWeapon Weapon { get; private init; }
	public string Id => Weapon.Name;
	public string Title { get; private init; }
	public GunSort Sort { get; private init; }
	public Dictionary<GunAction, GunClip> Clips { get; private init; }
	/// <summary>Where the arms and gun go to look down the sights. It starts from where they are held at the hip.</summary>
	public Transform[] AimPath { get; private set; } = [];
	public BBox WorldBounds { get; private init; }
	public Transform WorldMuzzle { get; private init; }
	public GunTracer Tracer { get; private init; }

	/// <summary>How long it takes to reload, or to take out another.</summary>
	public float ReloadTime => GunClip.IsSpent( Weapon ) ? Clips.GetValueOrDefault( GunAction.Reload )?.Length ?? Weapon.RaiseTime : Weapon.ReloadTime;
	public int StartAmmo => GunClip.IsSpent( Weapon ) ? Math.Max( SpentSpares, Weapon.StartAmmo ) : Weapon.StartAmmo;
	const int SpentSpares = 3;

	public bool IsKnife => Id == KnifeId;
	public bool IsGrenade => Weapon.IsGrenade;
	/// <summary>It goes on for as long as the trigger is held.</summary>
	public bool IsAutomatic => Burst == 0;
	/// <summary>It's aimed through a screen, which the game's campaign draws by itself.</summary>
	public bool HasScreen => Id == "javelin";
	public bool Launches => Weapon.Type == ProjectileType;
	public bool EjectsBrass => _view.Find( "tag_brass" ) >= 0;
	/// <summary>What it shoots drops like something that was thrown.</summary>
	public bool Lobs => Launches && Weapon.Class == GrenadeClass;
	public Hold Hold => IsKnife ? Hold.Hands : IsGrenade ? Hold.Grenade : Launches && !Lobs ? Hold.Launcher : Weapon.IsPistol ? Hold.Pistol : Hold.Rifle;
	bool IGunInfo.IsBolt => Weapon.BoltAction;
	float IGunInfo.MoveScale => Weapon.MoveScale;
	string IGunInfo.WorldFlash => Weapon.WorldFlash;
	string IGunInfo.WorldShell => Launches ? null : Weapon.WorldBrass;
	bool IGunInfo.HidesFlash => Weapon.Silenced || Effects.Has( Weapon.WorldFlash );
	public Reticle Reticle => new( Weapon.ReticleCenter, MathF.Max( 4, Weapon.ReticleCenterSize ), Weapon.ReticleSide, MathF.Max( 4, Weapon.ReticleSideSize ), Weapon.ReticleGap );
	public GunNumbers Numbers => new( Weapon.ClipSize, Weapon.Segmented, Weapon.ReloadTime, Weapon.ReloadEmptyTime, Weapon.ReloadStartTime, Weapon.ReloadEndTime, Weapon.FireTime, Weapon.RechamberTime, Weapon.MeleeTime, Weapon.MeleeDamage, Weapon.AimSpread, Weapon.Pellets, Weapon.ProjectileSpeed,
		Weapon.Class is 2 or 3 ? 500 : Weapon.IsPistol ? 350 : Weapon.Scope is not null ? 2200 : 1000, Weapon.IsShotgun ? MathF.Max( 500, Weapon.MaxRange ) : float.MaxValue );
	Task<Model> IGunInfo.LoadWorldAsync() => LoadWorldAsync();
	/// <summary>How many shots each pull of the trigger is good for, or 0 when it goes on.</summary>
	public int Burst => Weapon.FireType is >= 2 and <= 4 ? Weapon.FireType : Weapon.FireType == 1 ? 1 : 0;
	/// <summary>It under its barrel, or null.</summary>
	public string Other => Sort == GunSort.Attachments || Sort != GunSort.None && IsGuest( Weapon ) ? Weapon.Other : null;
	/// <summary>Which row of the game's effects its hits have.</summary>
	public int HitRow => Weapon.Impact switch { 1 => Ground.Small, 3 => Ground.Piercing, 4 => Ground.Pellets, _ => Ground.Large };

	GunSkeleton _view, _world, _blade;
	(string Zone, ZoneAnimation Animation) _aim;
	/// <summary>Where the first-person models are.</summary>
	Dictionary<string, (string Zone, ZoneModel Model)> _viewParts;
	ModelPiece[] _worldPieces;
	/// <summary>The models of the gun in other colours, by their numbers.</summary>
	Dictionary<int, ((string Zone, ZoneModel Model) View, (string Zone, ZoneModel Model)? World)> _camos = [];
	GameMount _host;
	readonly object _lock = new();
	ModelPiece[] _viewPieces;
	int _piecesCamo;
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, AnimTrack[]> _tracks = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The grenades that can be thrown by hand.</summary>
	static string[] Thrown => ["frag_grenade_mp", "flash_grenade_mp", "concussion_grenade_mp", "smoke_grenade_mp", C4, Claymore];
	public const string C4 = "c4_mp", Claymore = "claymore_mp";
	/// <summary>It stays where it was put until something sets it off.</summary>
	public bool IsCharge => Id is C4 or Claymore;
	public const string Frag = "frag_grenade_mp";

	/// <summary>What everyone can start a match with.</summary>
	public static string[] Choices => ["m16_mp", "ak47_mp", "m4_mp", "g3_mp", "g36c_mp", "m14_mp", "mp44_mp", "mp5_mp", "skorpion_mp", "uzi_mp", "ak74u_mp", "p90_mp", "saw_mp", "rpd_mp", "m60e4_mp", "winchester1200_mp", "m1014_mp", "m40a3_mp", "m21_mp", "dragunov_mp", "remington700_mp", "barrett_mp"];
	public static string PistolOf( string nation ) => nation switch { "american" => "beretta_mp", "british" => "usp_mp", _ => "colt45_mp" };
	/// <summary>The grenade that comes with a gun besides the usual one, like in the game's own classes.</summary>
	public static string SpecialWith( GunKind gun ) => gun?.Weapon.Class switch { 1 => "concussion_grenade_mp", 3 => "smoke_grenade_mp", _ => "flash_grenade_mp" };

	/// <summary>What the game hands out when it can't find a gun. Only the spawn menu has it.</summary>
	public const string Placeholder = "defaultweapon_mp";

	/// <summary>Whether players can hold it. What's under a barrel counts as well.</summary>
	public static bool IsGun( ZoneWeapon weapon ) => Thrown.Contains( weapon.Name ) || weapon.Type is BulletType or ProjectileType && weapon.Class <= RocketClass && weapon.ViewModel is not null && weapon.WorldModel is not null
		&& (weapon.KnifeModel is not null || weapon.Name == Placeholder || IsGuest( weapon )) && (weapon.Class != GrenadeClass || weapon.Inventory == AltInventory) && weapon.Name is not ("gl_mp" or "brick_blaster_mp");
	public static bool IsGuest( ZoneWeapon weapon ) => GuestNames.ContainsKey( weapon.Name );

	/// <summary>Every gun there is, and the knife by itself.</summary>
	public static GunKind[] All( GameMount host, GunParts parts )
	{
		if ( !parts.Models.TryGetValue( Arms, out var arms ) ) return [];
		var tracer = host.FindMaterial( TracerMaterial ) is { } streak ? new GunTracer( streak.Name, 4 ) : null;
		var found = new List<GunKind>();
		foreach ( var (_, weapon) in parts.Weapons.DistinctBy( x => x.Weapon.Name ) )
		{
			if ( !parts.Models.TryGetValue( weapon.ViewModel, out var view ) || !parts.Models.TryGetValue( weapon.WorldModel, out var world ) || !parts.Outsides.TryGetValue( weapon.WorldModel, out var pieces ) ) continue;
			var clips = GunClip.FindAll( weapon, parts );
			if ( !clips.ContainsKey( GunAction.Idle ) || !clips.ContainsKey( GunAction.Fire ) ) continue;
			bool under = weapon.Inventory == AltInventory;
			var plain = weapon.Name.EndsWith( Multiplayer ) ? weapon.Name[..^Multiplayer.Length] : weapon.Name;
			var extra = IsGuest( weapon ) ? null : Extras.GetValueOrDefault( plain.Split( '_' )[^1] );
			var title = weapon.Name == Placeholder ? "Default Weapon" : GuestNames.GetValueOrDefault( weapon.Name ) ?? (parts.Texts.GetValueOrDefault( weapon.Title ?? "" )?.Trim() is { Length: > 0 } text ? text : null) ?? plain.ToUpperInvariant();
			if ( extra is not null && !under ) title = $"{title} {extra}";
			var skeleton = new GunSkeleton().Add( weapon.WorldModel, world.Model.Bones, null );
			var viewParts = new Dictionary<string, (string, ZoneModel)>( StringComparer.OrdinalIgnoreCase ) { [Arms] = arms, [weapon.ViewModel] = view };
			var held = new GunSkeleton().Add( Arms, arms.Model.Bones, null ).Add( weapon.ViewModel, view.Model.Bones, HandBone );
			GunSkeleton blade = null;
			if ( weapon.KnifeModel is { } own && parts.Models.TryGetValue( own, out var knife ) )
			{
				viewParts[own] = knife;
				// It moves with the gun's animations, but is a model of its own that's only there while it's used
				held.AddBones( knife.Model.Bones, KnifeBone );
				blade = new GunSkeleton().Add( Arms, arms.Model.Bones, null ).Add( own, knife.Model.Bones, KnifeBone );
			}
			var camos = new Dictionary<int, ((string, ZoneModel), (string, ZoneModel)?)>();
			for ( int i = 1; i < weapon.ViewModels.Length; i++ )
				if ( weapon.ViewModels[i] is { } other && !other.Equals( weapon.ViewModel, StringComparison.OrdinalIgnoreCase ) && parts.Models.TryGetValue( other, out var colored ) )
					camos[i] = (colored, weapon.WorldModels[i] is { } far && parts.Models.TryGetValue( far, out var coloredWorld ) ? coloredWorld : null);
			found.Add( new()
			{
				_camos = camos,
				_host = host,
				Weapon = weapon,
				Title = title,
				Clips = clips,
				_aim = GunClip.FindAim( weapon, parts ),
				Tracer = weapon.Type == BulletType ? tracer : null,
				Sort = under ? GunSort.None : weapon.IsGrenade ? GunSort.Grenades : weapon.Type == ProjectileType ? GunSort.Launchers : extra is null ? GunSort.Guns : GunSort.Attachments,
				_view = held,
				_viewParts = viewParts,
				_blade = blade,
				_world = skeleton,
				_worldPieces = pieces,
				WorldBounds = BBox.FromBoxes( pieces.Select( x => x.Bounds ) ),
				WorldMuzzle = skeleton.PlaceOf( "tag_flash" )
			} );
		}
		found.AddRange( MixAll( parts, found.ToArray() ) );
		if ( MakeKnife( host, parts, found, arms ) is { } single ) found.Add( single );
		return found.ToArray();
	}

	/// <summary>The knife that comes with every gun, for those who want nothing else.</summary>
	static GunKind MakeKnife( GameMount host, GunParts parts, List<GunKind> guns, (string Zone, ZoneModel Model) arms )
	{
		var of = guns.FirstOrDefault( x => x.Weapon.Name == "m4_mp" ) ?? guns.FirstOrDefault( x => x._blade is not null );
		if ( of?._blade is null || of.Weapon.KnifeWorldModel is not { } outside || !parts.Models.TryGetValue( outside, out var world ) || !parts.Outsides.TryGetValue( outside, out var pieces ) ) return null;
		var gun = of.Weapon;
		var clips = of.Clips.Where( x => x.Key is GunAction.Slash or GunAction.Stab ).ToDictionary( x => x.Key, x => x.Value );
		if ( clips.Count == 0 ) return null;
		return new()
		{
			_host = host,
			Title = "Knife",
			Sort = GunSort.Knives,
			Clips = clips,
			_viewParts = of._viewParts,
			_view = of._blade,
			_blade = of._blade,
			Weapon = new()
			{
				Name = KnifeId,
				KnifeModel = gun.KnifeModel,
				WorldModel = outside,
				MeleeDamage = gun.MeleeDamage,
				MeleeTime = gun.MeleeTime,
				MeleeDelay = gun.MeleeDelay,
				ChargeTime = gun.ChargeTime,
				ChargeDelay = gun.ChargeDelay,
				SwipeSound = gun.SwipeSound,
				StabSound = gun.StabSound,
				AimFov = Held.GameFov,
				RaiseTime = 0.3f,
				AnimationSounds = gun.AnimationSounds
			},
			_world = new GunSkeleton().Add( outside, world.Model.Bones, null ),
			_worldPieces = pieces,
			WorldBounds = BBox.FromBoxes( pieces.Select( x => x.Bounds ) )
		};
	}

	public string PrefabPath => $"entities/weapons/{Id}.prefab";
	public string FullPrefabPath => $"mount://{GameMount.Id}/{PrefabPath}";
	string Path( string name ) => $"weapons/{Id}/{name}";
	string Url( string name, string extension ) => $"mount://{GameMount.Id}/{Path( name )}.{extension}";
	public bool HasCamo( int number ) => _camos.ContainsKey( number );
	string ViewModelPath( int camo ) => Url( HasCamo( camo ) ? $"view{camo}" : "view", "vmdl" );
	string WorldModelPathOf( int camo ) => Url( HasCamo( camo ) ? $"world{camo}" : "world", "vmdl" );
	public string BladePath => Url( "blade", "vmdl" );
	public string WorldModelPath => Url( "world", "vmdl" );
	public string GraphPath => Url( "graph", "ag" );
	public string AmmoPath => Url( "ammo", "ammo" );
	public string IconPath => Url( "icon", "vtex" );
	public string ScopePath => Url( "scope", "vtex" );
	string SkeletonPath => Url( "skeleton", "skel" );

	public void Register( MountContext context )
	{
		context.Add( ResourceType.Model, Path( "view" ), new ViewLoader( this, 0 ) );
		foreach ( int camo in _camos.Keys )
		{
			context.Add( ResourceType.Model, Path( $"view{camo}" ), new ViewLoader( this, camo ) );
			context.Add( ResourceType.Model, Path( $"world{camo}" ), new WorldLoader( this, camo ) );
		}
		if ( _blade is not null && !IsKnife ) context.Add( ResourceType.Model, Path( "blade" ), new BladeLoader( this ) );
		context.Add( ResourceType.AnimationSkeleton, Path( "skeleton" ), new SkeletonLoader( this ) );
		var clips = Clips.Values.DistinctBy( x => x.Name ).ToArray();
		foreach ( var clip in clips ) context.Add( ResourceType.AnimationClip, Path( clip.Name ), new ClipLoader( this, clip ) );
		// The game goes straight into an action, but drifts back to rest
		context.Add( ResourceType.AnimationGraph, Path( "graph" ), new ClipGraph( SkeletonPath, clips.Select( x => (x.Name, Url( x.Name, "anim" )) ).ToArray(),
			name => clips.First( x => x.Name == name ).Loops ? 0.2f : 0.05f, PrepareClips ) );
		context.Add( ResourceType.Model, Path( "world" ), new WorldLoader( this, 0 ) );
		if ( Weapon.Icon is not null ) context.Add( ResourceType.Texture, Path( "icon" ), new ImageLoader( Weapon.Icon ) );
		if ( IsKnife )
		{
			AddPrefab( context );
			return;
		}
		context.Add( ResourceType.GameResource, $"{Path( "ammo" )}.ammo", new AmmoLoader( this ) );
		if ( Weapon.Scope is not null ) context.Add( ResourceType.Texture, Path( "scope" ), new ImageLoader( Weapon.Scope ) );
		if ( Sort != GunSort.None ) AddPrefab( context );
	}

	/// <summary>Sandbox lists everything with this tag on the game's page of its weapons. Attachments and special versions are in the gun menu.</summary>
	void AddPrefab( MountContext context )
	{
		var prefab = new GunPrefab( this );
		if ( Sort != GunSort.Attachments && BaseOf( Id ) is null ) prefab.Tags.Add( "weapon" );
		context.Add( ResourceType.PrefabFile, PrefabPath, prefab );
	}

	/// <summary>Load everything that the first-person view needs without holding up the game.</summary>
	/// <param name="camo">Its colours, or 0 for the usual ones.</param>
	public async Task<(Model Model, Graph Graph)> LoadViewAsync( int camo = 0 )
	{
		if ( ResourceLibrary.Get<Model>( ViewModelPath( camo ) ) is null )
		{
			await GameTask.RunInThreadAsync( () => { foreach ( var piece in ReadView( camo ).Concat( ReadBlade() ) ) _host.Materials.Prepare( piece.Material ); } );
			await GameTask.MainThread();
		}
		var graph = await ClipGraph.LoadPreparedAsync( GraphPath );
		return (await Model.LoadAsync( ViewModelPath( camo ) ), graph);
	}

	public async Task<Model> LoadBladeAsync() => _blade is null || IsKnife ? null : await Model.LoadAsync( BladePath );

	public async Task<Model> LoadWorldAsync( int camo = 0 )
	{
		if ( ResourceLibrary.Get<Model>( WorldModelPathOf( camo ) ) is null )
		{
			await GameTask.RunInThreadAsync( () => { foreach ( var piece in ReadWorld( camo ) ) _host.Materials.Prepare( piece.Material ); } );
			await GameTask.MainThread();
		}
		return await Model.LoadAsync( WorldModelPathOf( camo ) );
	}

	ModelPiece[] ReadWorld( int camo ) => [.. _camos.GetValueOrDefault( camo ).World is { } other ? ModelPiece.Read( _host.GetZone( other.Zone ), other.Model ) : _worldPieces, .. _worldGrafts];

	(ZoneBone[], ModelPiece[]) ReadPart( string name )
	{
		var (zone, model) = _viewParts[name];
		return (model.Bones, ModelPiece.Read( _host.GetZone( zone ), model ));
	}

	ModelPiece[] ReadView( int camo )
	{
		// What another colour is made of is the same but for the materials
		(ZoneBone[], ModelPiece[]) plain( string name ) => name == Arms ? (_viewParts[name].Model.Bones, []) : name == Weapon.ViewModel && HasCamo( camo ) ? (_camos[camo].View.Model.Bones, ModelPiece.Read( _host.GetZone( _camos[camo].View.Zone ), _camos[camo].View.Model )) : ReadPart( name );
		(ZoneBone[], ModelPiece[]) part( string name )
		{
			var (bones, pieces) = plain( name );
			return name == Weapon.ViewModel && _grafts.Length > 0 ? (bones, [.. pieces.Where( x => !_losesIron || !IsIron( x.Material ) ), .. _grafts.SelectMany( x => x.Take( _host, bones ) )]) : (bones, pieces);
		}
		lock ( _lock )
		{
			if ( _viewPieces is { } known && _piecesCamo == camo ) return known;
			_piecesCamo = camo;
			return _viewPieces = _view.Assemble( part, Weapon.HiddenBones );
		}
	}

	ModelPiece[] ReadBlade() => _blade is null || IsKnife ? [] : _blade.Assemble( name => name == Arms ? (_viewParts[name].Model.Bones, []) : ReadPart( name ), [] );

	AnimTrack[] Tracks( string zone, ZoneAnimation animation ) => _tracks.GetOrAdd( animation.Name, _ => AnimReader.Read( _host.GetZone( zone ), animation ) );

	void PrepareClips()
	{
		foreach ( var clip in Clips.Values ) Tracks( clip.Zone, clip.Source );
		if ( _aim.Animation is null || AimBones.Select( x => Tracks( _aim.Zone, _aim.Animation ).FirstOrDefault( y => y.Bone.Equals( x, StringComparison.OrdinalIgnoreCase ) ) ).FirstOrDefault( x => x is not null ) is not { } aim ) return;
		int at = _view.Find( aim.Bone );
		if ( at < 0 ) return;

		// Everything hangs on this one bone, so moving the whole model does the same
		var bones = _view.Bones;
		var above = bones[at].Parent < 0 ? global::Transform.Zero : bones[bones[at].Parent].Place();
		var (rest, back) = (above.ToLocal( bones[at].Place() ), bones[at].Place().ToLocal( global::Transform.Zero ));
		AimPath = Enumerable.Range( 0, _aim.Animation.LastFrame + 1 ).Select( frame => above.ToWorld( AnimationRig.PoseOf( aim, frame, bones[at], rest ) ).ToWorld( back ) ).ToArray();
	}

	Model Build( string path, GunSkeleton skeleton, ModelPiece[] pieces, bool solid = false )
	{
		var builder = Model.Builder.WithName( path );
		ModelShapes.AddBones( builder, skeleton.Bones.Places() );
		foreach ( var piece in pieces ) builder.AddMesh( piece.ToMesh( _host.Materials ) );
		if ( solid ) ModelShapes.AddShape( builder, pieces );
		return builder.Create();
	}

	sealed class WorldLoader( GunKind gun, int camo ) : ResourceLoader<GameMount>
	{
		protected override object Load() => gun.Build( Path, gun._world, gun._world.Assemble( _ => (gun._world.Bones, gun.ReadWorld( camo )), gun.Weapon.HiddenBones ), true );
	}

	sealed class ViewLoader( GunKind gun, int camo ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var model = gun.Build( Path, gun._view, gun.ReadView( camo ) );
			gun._viewPieces = null;
			return model;
		}
	}

	sealed class BladeLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load() => gun.Build( Path, gun._blade, gun.ReadBlade() );
	}

	sealed class SkeletonLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildSkeleton( gun._view.Bones, Path );
	}

	sealed class ClipLoader( GunKind gun, GunClip clip ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildClip( gun._view.Bones, gun.SkeletonPath, clip.Source, gun.Tracks( clip.Zone, clip.Source ), Path );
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
