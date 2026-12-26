using BlackOps2.Formats;
using Sandbox.Animation;

namespace BlackOps2;

/// <summary>
/// A skeleton and the animations made for it. The game picks animations in its scripts, so what belongs
/// together is worked out from the names. All clips are listed as shared resources; a few basic ones are
/// also built into the models, to play without an animation graph.
/// </summary>
sealed class AnimationRig( GameMount host, string name, string modelName, string modelPrefix, params string[] clipPrefixes )
{
	/// <summary>Basic movements to build into models, by the word that names them.</summary>
	static readonly string[] Basics = ["idle", "walk", "run", "sprint", "crawl", "attack", "death"];

	/// <summary>
	/// Where the names don't lead to a good clip. Common zombies have no death of their own, as the game
	/// turns them into ragdolls, but the fire staff makes them collapse.
	/// </summary>
	static readonly Dictionary<string, string> Chosen = new()
	{
		["zombie/death"] = "ai_zombie_firestaff_death_collapse_a",
		["player/idle"] = "pb_stand_alert"
	};

	/// <summary>Special enemies come before the common zombie, whose prefix is the start of theirs.</summary>
	public static AnimationRig[] All( GameMount host ) =>
	[
		new( host, "leaper", "c_zom_leaper_body", null, "ai_leaper_", "ai_zombie_leaper_", "ai_zombie_quad_" ),
		new( host, "sloth", "c_zom_buried_sloth_fb", null, "ai_zombie_sloth_" ),
		new( host, "avogadro", "c_zom_avagadro_fb", null, "ai_zombie_avogadro_" ),
		new( host, "cellbreaker", "c_zom_cellbreaker_fb", null, "ai_zombie_cellbreaker_" ),
		new( host, "mech", "c_zom_mech_body", null, "ai_zombie_mech_" ),
		new( host, "ghost", "c_zom_zombie_buried_ghost_woman_fb", null, "ai_zombie_ghost_" ),
		new( host, "screecher", "c_zom_screecher_fb", null, "ai_zombie_screecher_" ),
		new( host, "robot", "veh_t6_dlc_zm_robot", "veh_t6_dlc_zm_robot", "ai_zombie_giant_robot_" ),
		new( host, "player", "c_zom_player_farmgirl_fb", "c_zom_player_", "pb_", "pt_", "p_zombie_perk", "p_revive_rev", "p_crouch_revive", "p_prone_revive" ),
		new( host, "zombie", "c_zom_zombie1_body01", null, "ai_zombie_" )
	];

	readonly Dictionary<string, (string Zone, ZoneAnimation Animation)> _clips = new( StringComparer.OrdinalIgnoreCase );
	ZoneBone[] _bones;
	HashSet<string> _boneNames;
	(string Name, ZoneAnimation Animation, AnimTrack[] Tracks)[] _basics;
	readonly object _lock = new();

	public string Name => name;
	public string ClipPath( string clip ) => $"mount://{host.Ident}/animations/{name}/{clip}.anim";

	/// <summary>Animations by the start of their name.</summary>
	public IEnumerable<ZoneAnimation> Find( string start ) => _clips.Values.Select( x => x.Animation )
		.Where( x => x.Name.StartsWith( start, StringComparison.OrdinalIgnoreCase ) ).OrderBy( x => x.Name, StringComparer.OrdinalIgnoreCase );

	/// <summary>An animation by its whole name, or null.</summary>
	public ZoneAnimation Get( string clip ) => clip is not null && _clips.TryGetValue( clip, out var found ) ? found.Animation : null;

	/// <summary>The bones that all players have in the same places. That leaves out the face, which is everyone's own.</summary>
	ZoneBone[] PeopleBones()
	{
		var kept = new List<ZoneBone>();
		var map = new int[_bones.Length];
		for ( int i = 0; i < _bones.Length; i++ )
		{
			var bone = _bones[i];
			map[i] = bone.Name == "head" || bone.Parent >= 0 && map[bone.Parent] < 0 ? -1 : kept.Count;
			if ( map[i] >= 0 ) kept.Add( new( bone.Name, bone.Parent < 0 ? -1 : map[bone.Parent], bone.Qx, bone.Qy, bone.Qz, bone.Qw, bone.X, bone.Y, bone.Z ) );
		}
		return kept.ToArray();
	}

	public ResourceLoader<GameMount> PeopleSkeleton() => new SkeletonLoader( PeopleBones, new() { [SoldierGraph.Arms] = "j_spinelower" } );
	public ResourceLoader<GameMount> PeopleClip( ZoneAnimation clip ) => new ClipLoader( this, _clips[clip.Name].Zone, clip, PeopleBones, $"mount://{host.Ident}/{SoldierClips.Skeleton}.skel" );

	public string SkeletonPath => $"mount://{host.Ident}/animations/{name}/skeleton.skel";

	/// <summary>Find this rig's own model among everything that was indexed.</summary>
	public bool SetBones( Dictionary<string, ZoneBone[]> skeletons )
	{
		if ( !skeletons.TryGetValue( modelName, out _bones ) ) return false;
		_boneNames = _bones.Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		return true;
	}

	/// <summary>Take an animation if it's made for this rig.</summary>
	public bool TryAdd( string zone, ZoneAnimation animation, AnimTrack[] tracks )
	{
		if ( !clipPrefixes.Any( x => animation.Name.StartsWith( x, StringComparison.OrdinalIgnoreCase ) ) ) return false;
		// Leave out animations of creatures that aren't in the game, like dogs
		if ( animation.Bones.Count( _boneNames.Contains ) * 2 <= animation.Bones.Length ) return true;
		_clips.TryAdd( animation.Name, (zone, animation) );
		if ( tracks is not null ) _tracks[animation.Name] = tracks;
		return true;
	}

	/// <summary>Whether a model has this skeleton. Nearly all zombies share theirs.</summary>
	public bool Fits( string model, ZoneBone[] bones )
	{
		if ( modelPrefix is not null && model.StartsWith( modelPrefix, StringComparison.OrdinalIgnoreCase ) && bones.Length >= _bones.Length / 2 ) return true;
		return bones.Length == _bones.Length && bones.Zip( _bones ).All( x => x.First.Name == x.Second.Name && x.First.Parent == x.Second.Parent );
	}

	public void Register( MountContext context )
	{
		context.Add( ResourceType.AnimationSkeleton, $"animations/{name}/skeleton", new SkeletonLoader( () => _bones ) );
		foreach ( var (clip, (zone, animation)) in _clips )
			context.Add( ResourceType.AnimationClip, $"animations/{name}/{clip}", new ClipLoader( this, zone, animation, () => _bones, SkeletonPath ) );
	}

	/// <summary>Build the basic movements into a model that this rig fits.</summary>
	public void AddTo( ModelBuilder builder, ZoneBone[] bones )
	{
		var rest = RestPose( bones );
		foreach ( var (label, animation, tracks) in ReadBasics() )
		{
			var target = builder.AddAnimation( label, animation.FrameRate ).WithLooping( animation.Looping );
			foreach ( var frame in Frames( animation, tracks, bones, rest ) ) target.AddFrame( frame );
		}
	}

	/// <summary>
	/// Whether an animation is one that models or enemies come with. Those are read while mounting, when every zone is
	/// open anyway: opening them again would hold up the first one to spawn by seconds.
	/// </summary>
	public static bool IsCommon( string animation, ZombieKind[] kinds ) => animation.StartsWith( "ai_", StringComparison.OrdinalIgnoreCase ) && animation.Split( '_' ).Any( Basics.Contains )
		|| Chosen.ContainsValue( animation ) || kinds.Any( x => x.Uses( animation ) );

	/// <summary>Read the animations that every model gets ahead of time. Safe on any thread.</summary>
	public void Prepare() => ReadBasics();

	readonly System.Collections.Concurrent.ConcurrentDictionary<string, AnimTrack[]> _tracks = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Read some animations ahead of time. Safe on any thread.</summary>
	public void Prepare( IEnumerable<string> names )
	{
		// One zone after the other, as only a few stay in memory
		foreach ( var (zone, animation) in names.Where( _clips.ContainsKey ).Select( x => _clips[x] ).OrderBy( x => x.Zone ) )
			if ( !_tracks.ContainsKey( animation.Name ) ) _tracks[animation.Name] = AnimReader.Read( host.GetZone( zone ), animation );
	}

	(string, ZoneAnimation, AnimTrack[])[] ReadBasics()
	{
		lock ( _lock )
		{
			if ( _basics is not null ) return _basics;
			var picked = Basics.Select( word => (word, Clip: PickBasic( word )) ).Where( x => x.Clip.Animation is not null );
			// One zone after the other, as only a few stay in memory
			var read = picked.OrderBy( x => x.Clip.Zone ).Select( x => (x.word, x.Clip.Animation, _tracks.GetValueOrDefault( x.Clip.Animation.Name ) ?? AnimReader.Read( host.GetZone( x.Clip.Zone ), x.Clip.Animation )) ).ToArray();
			return _basics = read.OrderBy( x => Array.IndexOf( Basics, x.word ) ).ToArray();
		}
	}

	(string Zone, ZoneAnimation Animation) PickBasic( string word )
	{
		if ( Chosen.TryGetValue( $"{name}/{word}", out var chosen ) && _clips.TryGetValue( chosen, out var clip ) ) return clip;

		// Names that go straight to the point first, as others can be for a different creature: idle_v1 before
		// quad_idle. Then the shortest, which is the plainest version: walk_v1 before walk_bus_v1.
		return _clips.Values.Where( x => x.Animation.Name.Split( '_' ).Contains( word ) )
			.OrderBy( x => clipPrefixes.Any( p => x.Animation.Name.StartsWith( p + word, StringComparison.OrdinalIgnoreCase ) ) ? 0 : 1 )
			.ThenBy( x => x.Animation.Name.Length ).ThenBy( x => x.Animation.Name ).FirstOrDefault();
	}

	/// <summary>Where each bone is relative to its parent in the bind pose.</summary>
	static Transform[] RestPose( ZoneBone[] bones )
	{
		var model = bones.Select( x => new Transform( new Vector3( x.X, x.Y, x.Z ), new Rotation( x.Qx, x.Qy, x.Qz, x.Qw ).Normal ) ).ToArray();
		return bones.Select( ( x, i ) => x.Parent < 0 ? model[i] : model[x.Parent].ToLocal( model[i] ) ).ToArray();
	}

	/// <summary>All of an animation, for the bones of some model.</summary>
	public static Transform[][] FramesOf( Zone zone, ZoneAnimation animation, ZoneBone[] bones ) => Frames( animation, AnimReader.Read( zone, animation ), bones, RestPose( bones ) ).ToArray();

	/// <param name="useOffsets">Add movements to the bones' own offsets, which first-person models have different from their bind pose.</param>
	static IEnumerable<Transform[]> Frames( ZoneAnimation animation, AnimTrack[] tracks, ZoneBone[] bones, Transform[] rest, bool useOffsets = false )
	{
		var byName = new Dictionary<string, AnimTrack>( StringComparer.OrdinalIgnoreCase );
		foreach ( var track in tracks ) byName.TryAdd( track.Bone, track );
		var moved = bones.Select( x => byName.GetValueOrDefault( x.Name ) ).ToArray();

		for ( int frame = 0; frame <= animation.LastFrame; frame++ )
		{
			var pose = new Transform[bones.Length];
			for ( int i = 0; i < pose.Length; i++ )
			{
				pose[i] = rest[i];
				if ( moved[i] is not { } track ) continue;
				var rotation = track.RotationAt( frame );
				var offset = track.OffsetAt( frame );
				pose[i].Rotation = new Rotation( rotation.X, rotation.Y, rotation.Z, rotation.W );
				if ( useOffsets && track.Offset is not null ) pose[i].Position = new Vector3( bones[i].Offset.X, bones[i].Offset.Y, bones[i].Offset.Z );
				pose[i].Position += new Vector3( offset.X, offset.Y, offset.Z );
			}
			yield return pose;
		}
	}

	public static Skeleton BuildSkeleton( ZoneBone[] bones, string path, Dictionary<string, string> masks = null )
	{
		var builder = new SkeletonBuilder();
		var rest = RestPose( bones );
		for ( int i = 0; i < rest.Length; i++ ) builder.AddBone( bones[i].Name, rest[i], bones[i].Parent < 0 ? null : bones[bones[i].Parent].Name );
		foreach ( var (mask, from) in masks ?? [] )
		{
			// Bones that aren't named get something in between, so name all of those above
			var weights = new Dictionary<string, float> { [from] = 1 };
			for ( int i = Array.FindIndex( bones, x => x.Name == from ); i >= 0 && bones[i].Parent >= 0; i = bones[i].Parent ) weights[bones[bones[i].Parent].Name] = 0;
			builder.AddBoneMask( mask, weights );
		}
		return builder.Create( path );
	}

	public static Clip BuildClip( ZoneBone[] bones, string skeletonPath, ZoneAnimation animation, AnimTrack[] tracks, bool useOffsets, string path )
	{
		var skeleton = Skeleton.Load( skeletonPath );
		if ( !skeleton.IsValid() ) return null;

		// s&box may keep the bones in another order
		var order = skeleton.Bones.Select( x => Array.FindIndex( bones, b => b.Name == x.Name ) ).ToArray();
		if ( order.Contains( -1 ) ) return null;

		var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = animation.FrameRate };
		foreach ( var frame in Frames( animation, tracks, bones, RestPose( bones ), useOffsets ) ) builder.AddFrame( order.Select( x => frame[x] ).ToArray() );
		return builder.Create( path );
	}

	/// <param name="masks">Names for parts of the body, by the bone they start at.</param>
	sealed class SkeletonLoader( Func<ZoneBone[]> bones, Dictionary<string, string> masks = null ) : ResourceLoader<GameMount>
	{
		protected override object Load() => BuildSkeleton( bones(), Path, masks );
	}

	sealed class ClipLoader( AnimationRig rig, string zone, ZoneAnimation animation, Func<ZoneBone[]> bones, string skeleton ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( !rig._tracks.TryGetValue( animation.Name, out var tracks ) ) tracks = AnimReader.Read( Host.GetZone( zone ), animation );
			return BuildClip( bones(), skeleton, animation, tracks, false, Path );
		}
	}
}
