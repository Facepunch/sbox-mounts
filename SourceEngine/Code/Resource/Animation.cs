using System;

namespace Source1;

/// <summary>What an animated model's skeleton and clips are created from.</summary>
internal sealed class SourceAnimations
{
	public const string SkeletonName = "skeleton.skel";
	public const string ModelSpace = "__ik_model_space";
	public bool HasModelSpaceTargets { get; }
	public const string IkRelease = "ik_release";
	public static string UnlatchChannel( string bone ) => $"unlatch:{bone}";
	public static string ReleaseChannel( string bone ) => $"release:{bone}";
	public static string HoldRestClip( string name ) => $"__hold/{name}";
	public static string UnlayeredClip( string name ) => $"__base/{name}";

	public (string Name, string Parent, Transform Local)[] Bones { get; }
	public IReadOnlyList<(string Name, float[] Weights)> Masks { get; }
	public string[] GroundBones { get; }
	public MdlFile.BakeSequenceStack BakeStack { get; }
	public string[] IkEndBones { get; }
	public Dictionary<string, MdlFile.ImportedAnimation> Clips { get; } = new( StringComparer.OrdinalIgnoreCase );

	const int MaxBakeWorkers = 8;
	readonly System.Threading.SemaphoreSlim _workers = new( MaxBakeWorkers );
	readonly Dictionary<string, Task> _bakes = new( StringComparer.OrdinalIgnoreCase );
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, MdlFile.BakedClip> _baked = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Overlapping requests wait on the same bake. Failed or cancelled clips may be retried.</summary>
	public Task Prefetch( string[] names )
	{
		var pending = new List<Task>();
		lock ( _bakes )
		{
			foreach ( var name in names )
			{
				if ( !_bakes.TryGetValue( name, out var task ) || task.IsFaulted || task.IsCanceled )
					_bakes[name] = task = BakeAsync( Clips[name] );
				pending.Add( task );
			}
		}

		return GameTask.WhenAll( pending.ToArray() );
	}

	private async Task BakeAsync( MdlFile.ImportedAnimation clip )
	{
		await _workers.WaitAsync();
		try
		{
			await GameTask.RunInThreadAsync( () => { _baked[clip.Name] = clip.ReadFrames(); } );
		}
		finally
		{
			_workers.Release();
		}
	}

	public MdlFile.BakedClip? TakeBaked( string name ) => _baked.TryRemove( name, out var baked ) ? baked : null;

	public SourceAnimations( (string Name, string Parent, Transform Local)[] bones, IReadOnlyList<(string Name, float[] Weights)> masks,
		IReadOnlyList<MdlFile.ImportedAnimation> clips, string[] ikEndBones, string[] groundBones, MdlFile.BakeSequenceStack bakeStack )
	{
		BakeStack = bakeStack;
		Bones = bones;
		HasModelSpaceTargets = bones.Any( b => b.Parent == ModelSpace );
		Masks = masks;
		IkEndBones = ikEndBones;
		GroundBones = groundBones;
		foreach ( var clip in clips )
		{
			Clips.TryAdd( clip.Name, clip );
		}
	}

	// Both are resources below the model they come from.
	public static string SkeletonPath( string model ) => $"{model}/{SkeletonName}";
	public static string ClipFolder( string model ) => model;
}

// Dropped weapons use the first frame of their world model's default sequence.
internal sealed class PickupPoseLoader : ResourceLoader<SourceGameMount>
{
	internal const string FileName = "pickup.ag";

	protected override object Load()
	{
		var model = Model.Load( Parent.Path );
		if ( !model.IsValid() || model.IsError ) return null;
		var clips = ModelClips.Of( model );
		var sequences = ModelSequences.Of( model );
		var sequence = sequences.All.FirstOrDefault();
		// Some carryable props put their first-person hold first. The loose prop uses its world idle.
		if ( sequence?.Activity?.StartsWith( "ACT_VM_", StringComparison.OrdinalIgnoreCase ) == true )
			sequence = sequences.Get( "idle" ) ?? sequence;
		if ( !clips.TryGetValue( sequence?.Name, out var clip ) || clips.Skeleton is null ) return null;
		var builder = Sandbox.Animation.Graph.Builder;
		builder.WithSkeleton( clips.Skeleton );
		return builder.Create( builder.Pose( clip, new Sandbox.Animation.GraphBuilder.PoseSettings() ), Path );
	}
}

internal sealed class SkeletonLoader : ResourceLoader<SourceGameMount>
{
	protected override object Load()
	{
		var animations = Host.Animations( Parent.RelativePath );
		if ( animations is null )
			return null;

		var builder = Sandbox.Animation.Skeleton.Builder;
		if ( animations.HasModelSpaceTargets ) builder.AddBone( SourceAnimations.ModelSpace, Transform.Zero );
		if ( animations.IkEndBones.Length > 0 ) builder.AddFloatChannelSet( SourceAnimations.IkRelease, animations.IkEndBones.Select( SourceAnimations.ReleaseChannel ).Concat( animations.GroundBones.Select( SourceAnimations.UnlatchChannel ) ).ToArray() );
		foreach ( var foot in animations.GroundBones ) builder.AddFloatChannelSet( GroundFoot.Set( foot ), GroundFoot.Channels.Select( c => GroundFoot.Channel( foot, c ) ).ToArray() );
		foreach ( var bone in animations.Bones )
		{
			builder.AddBone( bone.Name, bone.Local, bone.Parent ?? (animations.HasModelSpaceTargets ? SourceAnimations.ModelSpace : null) );
		}

		AddActionGripMasks( builder, animations.Bones.Select( b => b.Name ), animations.Clips.Values.Select( c => c.Metadata ) );

		// Planting uses the minimum latch across poses, so keep the base value out of the linear blend.
		if ( animations.GroundBones.Length > 0 )
		{
			var weights = animations.Bones.Where( b => b.Parent is null ).ToDictionary( b => b.Name, _ => 1f );
			if ( animations.HasModelSpaceTargets ) weights[SourceAnimations.ModelSpace] = 1;
			foreach ( var foot in animations.GroundBones ) weights[GroundFoot.Channel( foot, "latch" )] = 0;
			builder.AddBoneMask( GroundFoot.PoseMask, weights );
		}

		foreach ( var mask in animations.Masks )
		{
			var weights = new Dictionary<string, float>();
			for ( var bone = 0; bone < animations.Bones.Length; bone++ )
			{
				weights[animations.Bones[bone].Name] = Math.Clamp( mask.Weights[bone], 0, 1 );
			}
			foreach ( var foot in animations.GroundBones )
				foreach ( var channel in GroundFoot.Channels ) weights[GroundFoot.Channel( foot, channel )] = weights[foot];
			builder.AddBoneMask( mask.Name, weights );
		}

		return builder.Create( Path );
	}

	internal static void AddActionGripMasks( Sandbox.Animation.SkeletonBuilder skeleton, IEnumerable<string> bones, IEnumerable<SourceModelSequenceData> sequences )
	{
		var targets = sequences.Where( s => s is { Delta: true, IkTargets.Length: > 0 } && s.Activity?.StartsWith( "ACT_VM_" ) == true )
			.SelectMany( s => s.IkTargets ).Select( t => t.TargetBone ).Distinct();
		foreach ( var target in targets )
		{
			if ( !bones.Contains( target ) ) continue;
			skeleton.AddBoneMask( target, bones.ToDictionary( name => name, name => name == target ? 1f : 0f ), 0 );
		}
	}

}

/// <summary>Raw R2 MDL/RSEQ event. Read with Clip.GetEvents&lt;R2SequenceEvent&gt;().</summary>
public sealed class R2SequenceEvent : Sandbox.Animation.AnimationEvent
{
	public float Cycle { get; set; }
	public int Id { get; set; }
	public int Type { get; set; }
	public string Name { get; set; }
	public string Options { get; set; }
}

internal sealed class ClipLoader( string name ) : ResourceLoader<SourceGameMount>
{
	protected override object Load()
	{
		var animations = Host.Animations( Parent.RelativePath );
		if ( animations is null || !animations.Clips.TryGetValue( name, out var clip ) )
			return null;

		var skeleton = Sandbox.Animation.Skeleton.Load( SourceAnimations.SkeletonPath( Parent.Path ) );
		if ( !skeleton.IsValid() )
			return null;

		MdlFile.BakedClip baked;
		try
		{
			baked = animations.TakeBaked( name ) ?? clip.ReadFrames();
		}
		catch ( Exception e ) when ( MdlFile.IsDataError( e ) )
		{
			Log.Trace( $"{Path}: animation was not decoded: {e.Message}" );
			return null;
		}

		if ( baked.Frames is not { Length: > 0 } )
			return null;

		var sequence = Host is R2.Mount ? clip.Metadata : null;
		return BuildClip( skeleton, animations, baked, clip.FrameRate, clip.Delta, Path, sequence );
	}

	internal static Sandbox.Animation.Clip BuildClip( Sandbox.Animation.Skeleton skeleton, SourceAnimations animations,
		MdlFile.BakedClip baked, float rate, bool additive, string path = null, SourceModelSequenceData sequence = null )
	{
		var builder = Sandbox.Animation.Clip.Builder;
		builder.Skeleton = skeleton;
		builder.FrameRate = rate;
		builder.IsAdditive = additive;

		var bones = skeleton.Bones;
		var pose = new Transform[bones.Count];
		var offset = animations.HasModelSpaceTargets ? 1 : 0;
		if ( offset > 0 ) pose[0] = additive ? Transform.Zero.WithScale( 0 ) : Transform.Zero;
		for ( var i = 0; i < baked.Frames.Length; i++ )
		{
			var frame = baked.Frames[i];
			for ( var bone = offset; bone < pose.Length; bone++ )
			{
				var local = bone - offset < frame.Length ? frame[bone - offset] : additive ? Transform.Zero : bones[bone].LocalTransform;
				// An additive clip stores scale as its difference from one.
				pose[bone] = additive ? local.WithScale( local.Scale.x - 1 ) : local;
			}

			var cycle = baked.Frames.Length == 1 ? 0f : (float)i / (baked.Frames.Length - 1);
			builder.AddFrame( pose, sequence?.SampleMovement( cycle ) ?? Transform.Zero );
		}

		if ( sequence?.Events is { Length: > 0 } events )
			AddSequenceEvents( builder, events );

		if ( baked.Releases is not null )
			foreach ( var (channel, samples) in baked.Releases )
				builder.AddFloatChannelTrack( SourceAnimations.IkRelease, channel, samples );

		if ( baked.Ground is not null )
			foreach ( var (foot, tracks) in baked.Ground )
				for ( var i = 0; i < tracks.Length; i++ )
					builder.AddFloatChannelTrack( GroundFoot.Set( foot ), GroundFoot.Channel( foot, GroundFoot.Channels[i] ), tracks[i] );

		return builder.Create( path );
	}

	private static void AddSequenceEvents( Sandbox.Animation.ClipBuilder builder, SourceModelSequenceData.Event[] events )
	{
		const int maxClipEvents = 1024; // ClipBuilder.AddEvent limit.
		if ( events.Length > maxClipEvents )
			Log.Warning( $"R2: clip has {events.Length} events; use ModelSequences for events beyond {maxClipEvents}." );

		var lastMarker = -1f;
		foreach ( var ev in events.OrderBy( x => x.Cycle ).Take( maxClipEvents ) )
		{
			builder.AddEvent( ev.Cycle, new R2SequenceEvent
			{
				Cycle = ev.Cycle, Id = ev.Id, Type = ev.Type, Name = ev.Name, Options = ev.Options
			} );

			// Sync markers must be strictly increasing in [0, 1). Keep every payload above.
			if ( ev.Cycle == lastMarker || ev.Cycle == 1f ) continue;
			var marker = string.IsNullOrWhiteSpace( ev.Name ) ? ev.Id.ToString( System.Globalization.CultureInfo.InvariantCulture ) : ev.Name;
			builder.AddSyncEvent( ev.Cycle, marker );
			lastMarker = ev.Cycle;
		}
	}
}
