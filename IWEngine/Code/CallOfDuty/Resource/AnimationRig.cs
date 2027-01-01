using IWEngine.CallOfDuty.Formats;
using Sandbox.Animation;

namespace IWEngine.CallOfDuty;

/// <summary>A skeleton and the animations that are made for it, listed as resources of the mount.</summary>
/// <param name="rest">What was added to the places of bones that have none of their own. Animations say that by themselves.</param>
sealed class AnimationRig( GameMount host, string name, Func<GameBone[]> bones, Func<Dictionary<string, Vec3>> rest = null ) : ClipRig
{
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, GameAnimation> _clips = new( StringComparer.OrdinalIgnoreCase );
	readonly HashSet<string> _names = new( StringComparer.OrdinalIgnoreCase );

	public override string SkeletonPath => $"mount://{GameMount.Id}/animations/{name}/skeleton.skel";
	public override string ClipPath( string clip ) => $"mount://{GameMount.Id}/animations/{name}/{clip}.anim";
	Dictionary<string, Vec3> Rest => field ??= rest?.Invoke();
	public GameBone[] Bones => field ??= bones();

	/// <summary>An animation by its name, or null. The first time takes a moment.</summary>
	public GameAnimation Get( string clip )
	{
		if ( string.IsNullOrEmpty( clip ) ) return null;
		if ( _clips.TryGetValue( clip, out var found ) ) return found;
		return host.ReadAnimation( clip ) is { } read ? _clips[clip] = read : null;
	}

	public override void Register( MountContext context, IEnumerable<string> clips, string mask = null )
	{
		context.Add( ResourceType.AnimationSkeleton, $"animations/{name}/skeleton", new SkeletonLoader( this, mask ) );
		foreach ( var clip in clips.Where( _names.Add ) ) context.Add( ResourceType.AnimationClip, $"animations/{name}/{clip}", new ClipLoader( this, clip ) );
	}

	public override IGameClip Find( string clip ) => Get( clip );
	public override void Prepare( IEnumerable<IGameClip> which ) => _ = Bones;

	/// <summary>A bone in the waist that only bodies for multiplayer have, and what comes after it.</summary>
	const string Waist = "torso_stabilizer", Spine = "bip01 spine", Hips = "bip01 pelvis";

	/// <summary>Every bone by its parent, frame by frame.</summary>
	static IEnumerable<Transform[]> Frames( GameAnimation animation, GameBone[] bones, Dictionary<string, Vec3> rest )
	{
		var tracks = animation.Tracks.GroupBy( x => x.Bone ).ToDictionary( x => x.Key, x => x.First() );
		var moved = bones.Select( x => tracks.GetValueOrDefault( x.Name ) ).ToArray();
		// Animations of the campaign turn the spine right from the hips, so the bone in between has to do nothing
		int straight = tracks.ContainsKey( Waist ) || !tracks.ContainsKey( Spine ) || !tracks.ContainsKey( Hips ) ? -1 : Array.FindIndex( bones, x => x.Name == Waist );
		for ( int frame = 0; frame <= animation.LastFrame; frame++ )
		{
			var pose = new Transform[bones.Length];
			for ( int i = 0; i < pose.Length; i++ )
			{
				var offset = bones[i].Offset;
				if ( moved[i]?.Offsets is not null ) offset += moved[i].OffsetAt( frame ) + (rest?.GetValueOrDefault( bones[i].Name ) ?? default) * -1;
				pose[i] = new( offset.ToVector(), (i == straight ? new( 0, 0, 0, 1 ) : moved[i]?.Rotations is null ? bones[i].Rotation : moved[i].RotationAt( frame )).ToRotation().Normal );
			}
			yield return pose;
		}
	}

	sealed class SkeletonLoader( AnimationRig rig, string mask ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			var bones = rig.Bones;
			var builder = new SkeletonBuilder();
			foreach ( var bone in bones ) builder.AddBone( bone.Name, new( bone.Offset.ToVector(), bone.Rotation.ToRotation().Normal ), bone.Parent < 0 ? null : bones[bone.Parent].Name );
			if ( Array.FindIndex( bones, x => x.Name == mask ) is >= 0 and var from )
			{
				// Bones that aren't named get something in between, so name all of those above
				var weights = new Dictionary<string, float> { [mask] = 1 };
				for ( int i = bones[from].Parent; i >= 0; i = bones[i].Parent ) weights[bones[i].Name] = 0;
				builder.AddBoneMask( ArmsMask, weights );
			}
			return builder.Create( Path );
		}
	}

	sealed class ClipLoader( AnimationRig rig, string clip ) : ResourceLoader<GameMount>
	{
		protected override object Load()
		{
			if ( rig.Get( clip ) is not { } animation || Skeleton.Load( rig.SkeletonPath ) is not { } skeleton || !skeleton.IsValid() ) return null;
			// s&box may keep the bones in another order
			var bones = rig.Bones;
			var order = skeleton.Bones.Select( x => Array.FindIndex( bones, b => b.Name == x.Name ) ).ToArray();
			if ( order.Contains( -1 ) ) return null;
			var builder = new ClipBuilder { Skeleton = skeleton, FrameRate = animation.FrameRate };
			foreach ( var frame in Frames( animation, bones, rig.Rest ) ) builder.AddFrame( order.Select( x => frame[x] ).ToArray() );
			return builder.Create( Path );
		}
	}
}
