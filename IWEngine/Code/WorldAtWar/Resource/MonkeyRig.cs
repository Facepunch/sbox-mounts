using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>The dance of the Monkey Bomb.</summary>
sealed class MonkeyRig
{
	public const string ModelName = "weapon_zombie_monkey_bomb";
	const string Folder = "animations/monkey_bomb", Dance = "o_monkey_bomb", SoundEvent = "sndnt#";

	ZoneBone[] _bones;
	string _zone;
	ZoneAnimation _dance;
	GameMount _host;

	public string Clip => _dance.Name;
	public float Length => _dance.Duration;
	public (float Time, string Sound)[] Cues { get; private init; }

	/// <summary>Null when the installation doesn't have all of it.</summary>
	public static MonkeyRig Find( Dictionary<string, ZoneBone[]> skeletons, Dictionary<string, (string Zone, ZoneAnimation Animation)> animations )
	{
		if ( !skeletons.TryGetValue( ModelName, out var bones ) || !animations.TryGetValue( Dance, out var dance ) ) return null;
		return new()
		{
			_bones = bones,
			_zone = dance.Zone,
			_dance = dance.Animation,
			// The last one is the first of the next time around
			Cues = dance.Animation.Events.Where( x => x.Name.StartsWith( SoundEvent ) && x.Time < dance.Animation.Duration - 0.01f ).Select( x => (x.Time, x.Name[SoundEvent.Length..]) ).OrderBy( x => x.Time ).ToArray()
		};
	}

	string Url( string name, string extension ) => $"mount://{_host.Ident}/{Folder}/{name}.{extension}";
	public string GraphPath => Url( "graph", "ag" );

	public void Register( MountContext context, GameMount host )
	{
		_host = host;
		var skeleton = Url( "skeleton", "skel" );
		context.Add( ResourceType.AnimationSkeleton, $"{Folder}/skeleton", new SkeletonLoader( _bones ) );
		context.Add( ResourceType.AnimationClip, $"{Folder}/{Clip}", new ClipLoader( _bones, skeleton, _zone, _dance ) );
		context.Add( ResourceType.AnimationGraph, $"{Folder}/graph", new ClipGraph( skeleton, [(Clip, Url( Clip, "anim" ))], _ => 0, () => { } ) );
	}

	sealed class SkeletonLoader( ZoneBone[] bones ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildSkeleton( bones, Path );
	}

	sealed class ClipLoader( ZoneBone[] bones, string skeleton, string zone, ZoneAnimation animation ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildClip( bones, skeleton, animation, AnimReader.Read( Host.GetZone( zone ), animation ), false, Path );
	}
}
