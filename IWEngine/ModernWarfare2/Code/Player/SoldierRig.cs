using ModernWarfareTwo.Formats;
using Sandbox.Animation;

namespace ModernWarfareTwo;

/// <summary>The skeleton that all soldiers share, and the animations that are made for it.</summary>
sealed class SoldierRig( GameMount host, string zone, IReadOnlyDictionary<string, ZoneAnimation> clips, Func<ZoneBone[]> bones )
{
	public const string ArmsMask = "arms";
	const string Folder = "animations/soldiers";

	readonly System.Collections.Concurrent.ConcurrentDictionary<string, AnimTrack[]> _tracks = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _names = new( StringComparer.OrdinalIgnoreCase );

	public string SkeletonPath => $"mount://{GameMount.Id}/{Folder}/skeleton.skel";
	public string ClipPath( string clip ) => $"mount://{GameMount.Id}/{Folder}/{clip}.anim";
	public ZoneBone[] Bones => field ??= bones();

	/// <summary>An animation by its name, or null.</summary>
	public ZoneAnimation Get( string clip ) => string.IsNullOrEmpty( clip ) ? null : clips.GetValueOrDefault( clip );

	/// <summary>List the skeleton and some animations.</summary>
	/// <param name="mask">The bone where the part of the body begins that shoots and reloads.</param>
	public void Register( MountContext context, IEnumerable<string> names, string mask )
	{
		if ( _names.Count == 0 ) context.Add( ResourceType.AnimationSkeleton, $"{Folder}/skeleton", new SkeletonLoader( this, mask ) );
		foreach ( var clip in names.Where( _names.Add ) ) context.Add( ResourceType.AnimationClip, $"{Folder}/{clip}", new ClipLoader( this, clip ) );
	}

	/// <summary>Unpack some of them ahead of time, on a worker thread.</summary>
	public void Prepare( IEnumerable<ZoneAnimation> which )
	{
		_ = Bones;
		var all = host.GetZone( zone );
		foreach ( var clip in which ) _tracks.GetOrAdd( clip.Name, _ => AnimReader.Read( all, clip ) );
	}

	sealed class SkeletonLoader( SoldierRig rig, string mask ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var bones = rig.Bones;
			// Bones that aren't named get something in between, so name all of those above
			var weights = new Dictionary<string, float>();
			if ( Array.FindIndex( bones, x => x.Name == mask ) is >= 0 and var from )
			{
				weights[mask] = 1;
				for ( int i = bones[from].Parent; i >= 0; i = bones[i].Parent ) weights[bones[i].Name] = 0;
			}
			return AnimationRig.BuildSkeleton( bones, Path, ArmsMask, weights );
		}
	}

	sealed class ClipLoader( SoldierRig rig, string clip ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( rig.Get( clip ) is not { } animation ) return null;
			if ( !rig._tracks.TryRemove( animation.Name, out var tracks ) ) tracks = AnimReader.Read( Host.GetZone( rig.Zone ), animation );
			return AnimationRig.BuildClip( rig.Bones, rig.SkeletonPath, animation, tracks, Path );
		}
	}

	string Zone => zone;
}
