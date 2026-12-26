using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>How the mystery box moves.</summary>
enum BoxMove { Open, Close, Leave, Arrive }

/// <summary>The mystery box's own animations, and when it shows which gun.</summary>
sealed class BoxRig
{
	public const string ModelName = "p6_anim_zm_magic_box";
	const string Folder = "animations/mystery_box", RiseName = "o_zombie_magic_box_weapon_rise", SwitchEvent = "switch";

	static string NameOf( BoxMove move ) => $"o_zombie_magic_box_{move.ToString().ToLowerInvariant()}";

	ZoneBone[] _bones;
	Dictionary<BoxMove, (string Zone, ZoneAnimation Animation)> _moves;
	GameMount _host;

	/// <summary>When another gun shows up while they rise, in seconds.</summary>
	public float[] Switches { get; private init; }
	public float RiseTime { get; private init; }

	public string this[BoxMove move] => _moves[move].Animation.Name;
	public float TimeOf( BoxMove move ) => _moves[move].Animation.Duration;

	/// <summary>Null when the installation doesn't have all of it.</summary>
	public static BoxRig Find( Dictionary<string, ZoneBone[]> skeletons, Dictionary<string, (string Zone, ZoneAnimation Animation)> animations )
	{
		if ( !skeletons.TryGetValue( ModelName, out var bones ) || !animations.TryGetValue( RiseName, out var rise ) ) return null;
		var moves = new Dictionary<BoxMove, (string, ZoneAnimation)>();
		foreach ( var move in Enum.GetValues<BoxMove>() )
			if ( animations.TryGetValue( NameOf( move ), out var found ) ) moves[move] = found;
			else return null;
		return new() { _bones = bones, _moves = moves, RiseTime = rise.Animation.Duration, Switches = rise.Animation.Events.Where( x => x.Name == SwitchEvent ).Select( x => x.Time ).Order().ToArray() };
	}

	string Url( string name, string extension ) => $"mount://{_host.Ident}/{Folder}/{name}.{extension}";
	public string GraphPath => Url( "graph", "ag" );

	public void Register( MountContext context, GameMount host )
	{
		_host = host;
		context.Add( ResourceType.AnimationSkeleton, $"{Folder}/skeleton", new SkeletonLoader( _bones ) );
		foreach ( var (zone, animation) in _moves.Values ) context.Add( ResourceType.AnimationClip, $"{Folder}/{animation.Name}", new ClipLoader( _bones, Url( "skeleton", "skel" ), zone, animation ) );
		context.Add( ResourceType.AnimationGraph, $"{Folder}/graph", new ClipGraph( Url( "skeleton", "skel" ), _moves.Values.Select( x => (x.Animation.Name, Url( x.Animation.Name, "anim" )) ).ToArray(), _ => 0, () => { } ) );
	}

	internal sealed class SkeletonLoader( ZoneBone[] bones ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildSkeleton( bones, Path );
	}

	internal sealed class ClipLoader( ZoneBone[] bones, string skeleton, string zone, ZoneAnimation animation ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildClip( bones, skeleton, animation, AnimReader.Read( Host.GetZone( zone ), animation ), false, Path );
	}
}
