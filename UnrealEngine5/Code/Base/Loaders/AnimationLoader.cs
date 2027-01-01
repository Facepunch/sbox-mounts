using Sandbox.Animation;

namespace UnrealEngine5;

internal sealed class SkeletonLoader( string name, Dictionary<string, string> curves = null ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var rig = Host.ReadSkeleton( name );
		var builder = new SkeletonBuilder();
		for ( int i = 0; i < rig.Bones.Length; i++ )
		{
			var bone = rig.Bones[i];
			builder.AddBone( bone.Name, rig.Local[i], bone.Parent < 0 ? null : rig.Bones[bone.Parent].Name );
		}
		foreach ( var channels in (curves ?? rig.Curves).GroupBy( c => c.Value ) )
			builder.AddFloatChannelSet( channels.Key, channels.Select( c => c.Key ).ToArray() );
		return builder.Create( Path );
	}
}

internal sealed class AnimationNotify : AnimationEvent
{
	public string Name { get; init; }
}

internal sealed class AnimationLoader( string animation, MontageData montage = null, int index = 0 ) : ResourceLoader<GameMount>
{
	string clipRig;
	volatile Dictionary<string, string> clipCurves;

	protected override object Load()
	{
		if ( Host.Dependency( animation ) is not { } package ) return null;
		var data = new AnimationData( package );
		if ( Skeleton.Load( Host.SkeletonPath( data.Skeleton ) ) is not { IsError: false } skeleton ) return null;

		// Some sequences animate morphs absent from the shared skeleton.
		// Extend only this clip's rig, independent of which clip loads first.
		var rig = Host.ReadSkeleton( data.Skeleton );
		if ( data.CurveNames.Any( name => !rig.Curves.ContainsKey( name ) ) )
		{
			var curves = new Dictionary<string, string>( rig.Curves, StringComparer.OrdinalIgnoreCase );
			foreach ( var name in data.CurveNames ) curves.TryAdd( name, "MorphChannel" );
			clipRig = data.Skeleton;
			clipCurves = curves;
			skeleton = Skeleton.Load( Path + "/skeleton.skel" );
			if ( skeleton is not { IsError: false } ) return null;
		}

		var sampler = new AnimationData.Sampler( data, rig );
		var segment = montage?.Segments[index] ?? new MontageData.Segment( 0, null, 0, 0, data.Length, 1, 1 );
		float length = segment.To - segment.From;
		float speed = segment.Rate * data.Rate;
		if ( !(length > 0) || length > data.Length + 0.001f || !float.IsFinite( speed ) || speed == 0 ) return null;
		float from = speed < 0 ? segment.To : segment.From;
		float to = speed < 0 ? segment.From : segment.To;
		int count = Math.Max( 2, 1 + (int)MathF.Round( (data.Frames - 1) * (length / data.Length) ) );
		var builder = new ClipBuilder
		{
			Skeleton = skeleton,
			FrameRate = (count - 1) * Math.Abs( speed ) / length,
			DisableInterpolation = data.Step,
			IsAdditive = data.Additive != 0
		};

		var pose = sampler.CreatePose();
		var first = Transform.Zero;
		float startFrame = from / data.Length * (data.Frames - 1);
		float endFrame = to / data.Length * (data.Frames - 1);
		for ( int i = 0; i < count; i++ )
		{
			float frame = startFrame + (endFrame - startFrame) * i / (count - 1);
			sampler.Sample( pose, Math.Clamp( frame, 0, data.Frames - 1 ) );
			if ( i == 0 ) first = pose[0];

			var motion = Transform.Zero;
			if ( data.RootMotion ) motion = first.ToLocal( pose[0] ).WithScale( 1f );
			if ( data.RootMotion || data.ForceRootLock )
				pose[0] = data.RootLock switch { 1 => first, 2 => Transform.Zero, _ => rig.Local[0] };
			builder.AddFrame( pose, motion );
		}

		foreach ( var (name, values) in data.ReadCurves( count, from, to ) )
			builder.AddFloatChannelTrack( (clipCurves ?? rig.Curves)[name], name, values );
		foreach ( var notify in data.Notifies )
		{
			float time = speed < 0 ? from - notify.Time - notify.Duration : notify.Time - from;
			AddEvent( notify, time / length, notify.Duration / length );
		}

		if ( montage is not null && segment.Slot == 0 )
		{
			float duration = length / Math.Abs( speed );
			foreach ( var notify in montage.Notifies )
				AddEvent( notify, (notify.Time - segment.Start) / duration, notify.Duration / duration );
		}
		return builder.Create( Path );

		void AddEvent( AnimationData.Notify notify, float start, float duration )
		{
			if ( start > 1 || start + duration < 0 ) return;
			float end = Math.Min( 1, start + duration );
			start = Math.Max( 0, start );
			builder.AddEvent( start, new AnimationNotify { Name = notify.Name }, end - start );
		}
	}

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		if ( clipCurves is not null && name.Equals( "skeleton.skel", StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationSkeleton;
			return new SkeletonLoader( clipRig, clipCurves );
		}
		type = ResourceType.AnimationGraph;
		return name.Equals( "loop.ag", StringComparison.OrdinalIgnoreCase ) ? new LoopGraphLoader( animation ) : null;
	}
}

internal sealed class LoopGraphLoader( string name ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		if ( Clip.Load( Host.ClipPath( name ) ) is not { IsError: false } clip ) return null;
		var graph = new GraphBuilder().WithSkeleton( clip.Skeleton );
		var pose = graph.Clip( clip );
		if ( clip.IsAdditive )
			pose = graph.Layers( graph.ReferencePose() ).AddLayer( pose, new() { BlendMode = Host.BlendMode( name ) } );
		return graph.Create( pose, Path );
	}
}
