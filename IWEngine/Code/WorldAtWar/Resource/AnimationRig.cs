using IWEngine.WorldAtWar.Formats;
using Sandbox.Animation;

namespace IWEngine.WorldAtWar;

/// <summary>
/// A skeleton and the animations made for it. The game picks animations in its scripts, so what belongs
/// together is worked out from the names. All clips are listed as shared resources; a few basic ones are
/// also built into the models, to play without an animation graph.
/// </summary>
sealed class AnimationRig( GameMount host, string name, string modelName, string modelPrefix, string faceName, params string[] clipPrefixes ) : ClipRig
{
	/// <summary>Basic movements to build into models, by the word that names them.</summary>
	static string[] Basics => ["idle", "walk", "run", "sprint", "crawl", "attack", "death"];

	/// <summary>Those with longer names come first, as the start of them is another's.</summary>
	public static AnimationRig[] All( GameMount host ) =>
	[
		new( host, "dog", "zombie_wolf", null, null, "zombie_dog_", "german_shepherd_", "german_shepard_" ),
		new( host, People, "char_usa_marine_player_body1_1", "char_usa_marine_player", null, "pb_", "pt_", "mp_mantle", "p_" ),
		new( host, "arms", "viewmodel_usa_marine_arms", "viewmodel_usa_marine_", null, "viewmodel_", "player_view" ),
		new( host, "zombie", "char_ger_honorgd_body1_1", null, "char_ger_honorgd_zombiehead1_1", "ai_zombie_" )
	];

	readonly Dictionary<string, (string Zone, ZoneAnimation Animation)> _clips = new( StringComparer.OrdinalIgnoreCase );
	ZoneBone[] _bones;
	/// <summary>The bones of the face, which only heads have. The animations are for both together.</summary>
	ZoneBone[] _face = [];
	HashSet<string> _boneNames;
	(string Name, ZoneAnimation Animation, AnimTrack[] Tracks)[] _basics;
	readonly object _lock = new();

	/// <summary>The rig of the players.</summary>
	public const string People = "player";

	public string Name => name;
	public override string ClipPath( string clip ) => $"mount://{host.Ident}/animations/{name}/{clip}.anim";

	/// <summary>Animations by the start of their name.</summary>
	public IEnumerable<ZoneAnimation> FindAll( string start ) => _clips.Values.Select( x => x.Animation )
		.Where( x => x.Name.StartsWith( start, StringComparison.OrdinalIgnoreCase ) ).OrderBy( x => x.Name, StringComparer.OrdinalIgnoreCase );

	/// <summary>An animation by its whole name, or null.</summary>
	public ZoneAnimation Get( string clip ) => clip is not null && _clips.TryGetValue( clip, out var found ) ? found.Animation : null;
	public override IGameClip Find( string clip ) => Get( clip );

	public override string SkeletonPath => $"mount://{host.Ident}/animations/{name}/skeleton.skel";

	/// <summary>Find this rig's own model among everything that was indexed.</summary>
	public bool SetBones( Dictionary<string, ZoneBone[]> skeletons )
	{
		if ( !skeletons.TryGetValue( modelName, out _bones ) ) return false;
		if ( faceName is not null && skeletons.TryGetValue( faceName, out var head ) ) _face = FindFace( head );
		_boneNames = _bones.Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		return true;
	}

	const string HeadBone = "j_head";

	/// <summary>Everything that hangs from the head and isn't part of the body, by its place on the head.</summary>
	ZoneBone[] FindFace( ZoneBone[] head )
	{
		int top = Array.FindIndex( head, x => x.Name == HeadBone ), own = Array.FindIndex( _bones, x => x.Name == HeadBone );
		if ( top < 0 || own < 0 ) return [];
		var known = _bones.Select( x => x.Name ).ToHashSet( StringComparer.OrdinalIgnoreCase );
		// Parents always come first
		var places = new Dictionary<int, int> { [top] = own };
		var face = new List<ZoneBone>();
		for ( int i = top + 1; i < head.Length; i++ )
		{
			if ( known.Contains( head[i].Name ) || !places.TryGetValue( head[i].Parent, out int parent ) ) continue;
			places[i] = _bones.Length + face.Count;
			face.Add( head[i] with { Parent = parent } );
		}
		_headPlace = head[top].Place();
		return face.ToArray();
	}

	Transform _headPlace;

	static ZoneBone Put( ZoneBone bone, Transform place ) => bone with { X = place.Position.x, Y = place.Position.y, Z = place.Position.z, Qx = place.Rotation.x, Qy = place.Rotation.y, Qz = place.Rotation.z, Qw = place.Rotation.w };

	/// <summary>The bones of a body with those of a face, for a head to follow.</summary>
	public ZoneBone[] Complete( ZoneBone[] bones )
	{
		if ( _face.Length == 0 || bones.Length != _bones.Length ) return bones;
		var head = bones[Array.FindIndex( bones, x => x.Name == HeadBone )].Place();
		return [.. bones, .. _face.Select( x => Put( x, head.ToWorld( _headPlace.ToLocal( x.Place() ) ) ) )];
	}

	/// <summary>Everyone's lips are somewhere else, but only one set of bones gets moved. Faces keep their shape when they hang from those.</summary>
	/// <returns>Null if it isn't a head for this.</returns>
	public ZoneBone[] AlignFace( ZoneBone[] bones )
	{
		int top = Array.FindIndex( bones, x => x.Name == HeadBone );
		if ( _face.Length == 0 || top < 0 || bones.Any( x => x.Name == "j_mainroot" ) ) return null;
		var head = bones[top].Place();
		return bones.Select( x => Array.FindIndex( _face, y => y.Name == x.Name ) is >= 0 and var i ? Put( x, head.ToWorld( _headPlace.ToLocal( _face[i].Place() ) ).WithRotation( x.Place().Rotation ) ) : x ).ToArray();
	}

	/// <summary>Take an animation if it's made for this rig.</summary>
	public bool TryAdd( string zone, ZoneAnimation animation )
	{
		if ( !clipPrefixes.Any( x => animation.Name.StartsWith( x, StringComparison.OrdinalIgnoreCase ) ) ) return false;
		// Leave out animations of creatures that aren't in the game, like dogs
		if ( animation.Bones.Count( _boneNames.Contains ) * 2 <= animation.Bones.Length ) return true;
		_clips.TryAdd( animation.Name, (zone, animation) );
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
		context.Add( ResourceType.AnimationSkeleton, $"animations/{name}/skeleton", new SkeletonLoader( () => Complete( _bones ), name == People ? new() { [ArmsMask] = "j_spinelower" } : null ) );
		foreach ( var (clip, (zone, animation)) in _clips )
			context.Add( ResourceType.AnimationClip, $"animations/{name}/{clip}", new ClipLoader( this, zone, animation, () => Complete( _bones ), SkeletonPath ) );
	}

	/// <remarks>All of them are listed already.</remarks>
	public override void Register( MountContext context, IEnumerable<string> clips, string mask = null ) { }

	public override void Prepare( IEnumerable<IGameClip> which ) => Prepare( which.Select( x => x.Name ).Distinct() );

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
		// Names that go straight to the point first, as others can be for a different creature: idle_v1 before
		// quad_idle. Then the shortest, which is the plainest version: walk_v1 before walk_bus_v1.
		var picked = _clips.Values.Where( x => x.Animation.Name.Split( '_' ).Contains( word ) )
			.OrderBy( x => clipPrefixes.Any( p => x.Animation.Name.StartsWith( p + word, StringComparison.OrdinalIgnoreCase ) ) ? 0 : 1 )
			.ThenBy( x => x.Animation.Name.Length ).ThenBy( x => x.Animation.Name ).FirstOrDefault();
		// Some are only the difference to another pose, and the whole movement has a name of its own
		return picked.Animation is not null && _clips.TryGetValue( $"{picked.Animation.Name}_delta", out var whole ) ? whole : picked;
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
