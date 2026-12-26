using BlackOps2.Formats;
using Sandbox.Animation;

namespace BlackOps2;

/// <summary>First-person arms, shared by all guns.</summary>
sealed record GunArms( string Name, ZoneBone[] Bones, ModelPiece[] Pieces )
{
	/// <summary>Whose arms to use, best first. The game has some for every survivor.</summary>
	static readonly string[] Names = ["c_zom_engineer_viewhands", "c_zom_dempsey_viewhands", "c_zom_farmgirl_viewhands"];

	public static GunArms Find( Zone zone ) => Names.Select( x => zone.Assets.Models.GetValueOrDefault( x ) ).FirstOrDefault( x => x is not null ) is { } model
		? new( model.Name, model.Bones, ModelPiece.Read( zone, model ) ) : null;

	public bool IsBetterThan( GunArms other ) => other is null || Array.IndexOf( Names, Name ) < Array.IndexOf( Names, other.Name );
}

/// <summary>A gun from the game: what it's made of, and the resources that come from it.</summary>
sealed partial class GunKind
{
	/// <summary>
	/// Left out: attachments that the game treats as guns, the other hand of pairs, variations with the same name, and
	/// what only belongs to a part of a map.
	/// </summary>
	static string[] Skipped => ["gl_", "sf_", "dualoptic_", "staff_revive", "jetgun_upgraded", "knife_", "minigun_alcatraz", "blundersplat_bullet", "blundersplat_explosive", "tower_trap",
		"falling_hands", "electrocuted_hands", "screecher_arms", "lightning_hands", "defaultweapon", "fivesevendw", "fivesevenlh", "m1911lh", "mp40_stalker", "ak74u_extclip", "beretta93r_extclip"];
	const string UpgradedSuffix = "_upgraded_zm";
	const int BulletType = 0, ProjectileType = 2;
	/// <summary>What the game calls the knife, those that are better, and how someone who just bought one plays with it.</summary>
	static string[] Blades => ["knife_zm", "bowie_knife_zm", "tazer_knuckles_zm", "zombie_bowie_flourish", "zombie_tazer_flourish", "syrette_zm", "electrocuted_hands_zm", .. Shields];
	/// <summary>Held up in front, by map.</summary>
	internal static string[] Shields => ["riotshield_zm", "alcatraz_shield_zm", "tomb_shield_zm"];
	/// <summary>Perks come in these.</summary>
	const string Bottle = "zombie_perk_bottle_";
	const string HandBone = "tag_weapon", KnifeBone = "tag_knife_attach", GunBone = "j_gun", TorsoBone = "tag_torso";

	public ZoneWeapon Weapon { get; private init; }
	public string Id { get; private init; }
	public string Title { get; private set; }
	public Dictionary<GunAction, GunClip> Clips { get; private init; }
	/// <summary>Where the arms and gun go to look down the sights, from start to end.</summary>
	public Transform[] AimPath { get; private set; } = [];
	public BBox WorldBounds { get; private set; }
	public Transform WorldMuzzle { get; private set; }

	public bool Upgraded => Weapon.Name.EndsWith( UpgradedSuffix );
	public bool Launches => Weapon.Type == ProjectileType;
	public bool EjectsBrass => _view.Find( "tag_brass" ) >= 0;
	public bool IsRayGun => Weapon.Name.StartsWith( "ray" );

	string _zone;
	GunSkeleton _view, _world;
	ZoneAnimation _aim;
	Dictionary<string, (ZoneBone[] Bones, ModelPiece[] Pieces)> _worldParts;
	GunArms _arms;
	/// <summary>What the Pack-a-Punch does to its looks.</summary>
	GunFinish _finish;
	GameMount _host;
	readonly object _lock = new();
	ModelPiece[] _viewPieces;
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, AnimTrack[]> _tracks = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Take a gun if this zone has all of it.</summary>
	public static GunKind Find( string zoneName, Zone zone, ZoneWeapon weapon )
	{
		var models = zone.Assets.Models;
		if ( weapon.Type is not (BulletType or ProjectileType) || !weapon.Name.EndsWith( "_zm" ) || Skipped.Any( weapon.Name.StartsWith ) || weapon.Name.Contains( "_melee" ) || weapon.Name.Contains( "_dart" ) ) return null;
		if ( weapon.ViewModel is null || weapon.WorldModel is null || !models.ContainsKey( weapon.ViewModel ) || !models.TryGetValue( weapon.WorldModel, out var body ) ) return null;
		if ( weapon.ViewParts.Concat( weapon.WorldParts ).Any( x => !models.ContainsKey( x.Model ) ) ) return null;
		var clips = GunClip.FindAll( weapon, zone.Assets.Animations );
		if ( !clips.ContainsKey( GunAction.Idle ) || !clips.ContainsKey( GunAction.Fire ) ) return null;

		var world = new GunSkeleton().Add( weapon.WorldModel, body.Bones, null );
		foreach ( var part in weapon.WorldParts ) world.Add( part, models[part.Model].Bones, HandBone );
		var parts = weapon.WorldParts.Select( x => x.Model ).Append( weapon.WorldModel ).Distinct()
			.ToDictionary( x => x, x => (models[x].Bones, ModelPiece.Read( zone, models[x] )), StringComparer.OrdinalIgnoreCase );
		var bounds = parts[weapon.WorldModel].Item2.Select( x => x.Bounds ).ToArray();
		if ( bounds.Length == 0 ) return null;

		return new()
		{
			_finish = weapon.Name.EndsWith( UpgradedSuffix ) ? GunFinish.Find( weapon.Camo, zoneName ) : null,
			Weapon = weapon,
			Id = weapon.Name[..^3],
			Clips = clips,
			_zone = zoneName,
			_aim = GunClip.FindAim( weapon, zone.Assets.Animations ),
			_world = world,
			_worldParts = parts,
			WorldBounds = BBox.FromBoxes( bounds ),
			WorldMuzzle = world.PlaceOf( "tag_flash" ),
			ViewBones = weapon.ViewParts.Select( x => x.Model ).Append( weapon.ViewModel ).Distinct().ToDictionary( x => x, x => models[x].Bones, StringComparer.OrdinalIgnoreCase )
		};
	}

	/// <summary>Take a knife, or something else that hands can hold, if this zone has all of it.</summary>
	public static GunKind FindBlade( string zoneName, Zone zone, ZoneWeapon weapon )
	{
		if ( !Blades.Contains( weapon.Name ) && !Throwables.Has( weapon.Name ) && !weapon.Name.StartsWith( Bottle ) || weapon.ViewModel is null || !zone.Assets.Models.TryGetValue( weapon.ViewModel, out var model ) ) return null;
		var clips = GunClip.FindAll( weapon, zone.Assets.Animations );
		if ( !clips.ContainsKey( GunAction.Slash ) && !clips.ContainsKey( GunAction.FirstRaise ) && !clips.ContainsKey( GunAction.PullPin ) ) return null;
		// One of them has a bone without a name
		var bones = model.Bones.Select( x => x.Name.Length > 0 ? x : x with { Name = "blade" } ).ToArray();
		return new() { Weapon = weapon, Id = weapon.Name.EndsWith( "_zm" ) ? weapon.Name[..^3] : weapon.Name, Clips = clips, _zone = zoneName, _isBlade = true, ViewBones = new() { [weapon.ViewModel] = bones } };
	}

	bool _isBlade;
	Dictionary<string, ZoneBone[]> ViewBones { get; init; }

	public string PrefabPath => $"entities/weapons/{(Upgraded ? "upgraded/" : "")}{Id}.prefab";
	string Path( string name ) => $"weapons/{Id}/{name}";
	string Url( string name, string extension ) => $"mount://{_host.Ident}/{Path( name )}.{extension}";
	public string ViewModelPath => Url( "view", "vmdl" );
	public string WorldModelPath => Url( "world", "vmdl" );
	public string GraphPath => Url( "graph", "ag" );
	public string AmmoPath => Url( "ammo", "ammo" );
	public string IconPath => Url( "icon", "vtex" );
	public string ScopePath => Url( "scope", "vtex" );
	string SkeletonPath => Url( "skeleton", "skel" );

	public void Register( MountContext context, GameMount host, GunArms arms, IReadOnlyDictionary<string, string> texts )
	{
		_host = host;
		_arms = arms;
		Title = texts.GetValueOrDefault( Weapon.Title ?? "" ) is { Length: > 0 } title ? title : Id;
		if ( IsCharge ) return;
		_view = new GunSkeleton().Add( arms.Name, arms.Bones, null ).Add( Weapon.ViewModel, ViewBones[Weapon.ViewModel], Clips.ContainsKey( GunAction.Slash ) && !Shields.Contains( Weapon.Name ) ? KnifeBone : HandBone );
		foreach ( var part in Weapon.ViewParts ) _view.Add( part, ViewBones[part.Model], GunBone );

		context.Add( ResourceType.Model, Path( "view" ), new ViewLoader( this ) );
		context.Add( ResourceType.AnimationSkeleton, Path( "skeleton" ), new SkeletonLoader( this ) );
		var clips = Clips.Values.DistinctBy( x => x.Name ).ToArray();
		foreach ( var clip in clips ) context.Add( ResourceType.AnimationClip, Path( clip.Name ), new ClipLoader( this, clip.Source ) );
		// The game goes straight into an action, but drifts back to rest
		context.Add( ResourceType.AnimationGraph, Path( "graph" ), new ClipGraph( SkeletonPath, clips.Select( x => (x.Name, Url( x.Name, "anim" )) ).ToArray(),
			name => clips.First( x => x.Name == name ).Loops ? 0.25f : 0.05f, PrepareClips ) );
		if ( _isBlade ) return;

		context.Add( ResourceType.Model, Path( "world" ), new WorldLoader( this ) );
		context.Add( ResourceType.GameResource, $"{Path( "ammo" )}.ammo", new AmmoLoader( this ) );
		if ( Weapon.Icon is not null ) context.Add( ResourceType.Texture, Path( "icon" ), new ImageLoader( Weapon.Icon ) );
		if ( Weapon.Scope is not null ) context.Add( ResourceType.Texture, Path( "scope" ), new ImageLoader( Weapon.Scope ) );
		// The spawn menu shows those of the shelves. This one is for the rounds, and for what was saved before there were any
		context.Add( ResourceType.PrefabFile, PrefabPath, new GunPrefab( this ) );
	}

	/// <summary>Load everything that the first-person view needs without holding up the game.</summary>
	public async Task<(Model Model, Graph Graph)> LoadViewAsync()
	{
		if ( ResourceLibrary.Get<Model>( ViewModelPath ) is null )
		{
			await GameTask.RunInThreadAsync( () => { foreach ( var piece in ReadView() ) _host.Materials.Prepare( piece.Material, _finish?.For( piece.Material ) ); } );
			await GameTask.MainThread();
		}
		var graph = await ClipGraph.LoadPreparedAsync( GraphPath );
		return (await Model.LoadAsync( ViewModelPath ), graph);
	}

	public async Task<Model> LoadWorldAsync()
	{
		if ( ResourceLibrary.Get<Model>( WorldModelPath ) is null )
		{
			await GameTask.RunInThreadAsync( () => { foreach ( var piece in _worldParts.Values.SelectMany( x => x.Pieces ) ) _host.Materials.Prepare( piece.Material, _finish?.For( piece.Material ) ); } );
			await GameTask.MainThread();
		}
		return await Model.LoadAsync( WorldModelPath );
	}

	ModelPiece[] ReadView()
	{
		lock ( _lock )
		{
			if ( _viewPieces is not null ) return _viewPieces;
			var zone = _host.GetZone( _zone );
			return _viewPieces = _view.Assemble( name => name == _arms.Name ? (_arms.Bones, _arms.Pieces)
				: zone.Assets.Models[name] is var model ? (model.Bones, ModelPiece.Read( zone, model )) : default, Weapon.HiddenBones );
		}
	}

	AnimTrack[] Tracks( ZoneAnimation animation ) => _tracks.GetOrAdd( animation.Name, _ => AnimReader.Read( _host.GetZone( _zone ), animation ) );

	void PrepareClips()
	{
		foreach ( var clip in Clips.Values ) Tracks( clip.Source );
		if ( _aim is null || Tracks( _aim ).FirstOrDefault( x => x.Bone.Equals( TorsoBone, StringComparison.OrdinalIgnoreCase ) ) is not { } torso ) return;

		// Everything hangs on this one bone, so moving the whole model does the same
		var back = _view.PlaceOf( TorsoBone ).ToLocal( global::Transform.Zero );
		AimPath = Enumerable.Range( 0, _aim.LastFrame + 1 ).Select( frame =>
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
			var pieces = gun._world.Assemble( x => gun._worldParts[x], gun.Weapon.HiddenBones );
			var builder = Model.Builder.WithName( Path );
			ModelLoader.AddBones( builder, gun._world.Bones );
			AddMeshes( builder, pieces, gun );
			ModelLoader.AddShape( builder, pieces );
			return builder.Create();
		}
	}

	static void AddMeshes( ModelBuilder builder, IEnumerable<ModelPiece> pieces, GunKind gun )
	{
		foreach ( var piece in pieces )
		{
			builder.AddMesh( piece.ToMesh( gun._host.Materials, gun._finish ) );
			foreach ( var glow in piece.ToGlow( gun._host.Materials, gun._finish ) ) builder.AddMesh( glow );
		}
	}

	sealed class ViewLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var builder = Model.Builder.WithName( Path );
			ModelLoader.AddBones( builder, gun._view.Bones );
			AddMeshes( builder, gun.ReadView(), gun );
			gun._viewPieces = null;
			return builder.Create();
		}
	}

	sealed class SkeletonLoader( GunKind gun ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildSkeleton( gun._view.Bones, Path );
	}

	sealed class ClipLoader( GunKind gun, ZoneAnimation animation ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildClip( gun._view.Bones, gun.SkeletonPath, animation, gun.Tracks( animation ), true, Path );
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
