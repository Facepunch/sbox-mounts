using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;
using AnimClip = Sandbox.Animation.Clip;
using AnimSkeleton = Sandbox.Animation.Skeleton;
using GB = Sandbox.Animation.GraphBuilder;
using SMB = Sandbox.Animation.GraphBuilder.StateMachineBuilder;

namespace Prey;

/// <summary>A rig's skeleton at rest, which its animations are made for.</summary>
internal sealed class RigSkeleton( Rig rig ) : ResourceLoader<PreyGameMount>
{
	protected override object Load()
	{
		var source = Host.GetSource( rig );
		var builder = AnimSkeleton.Builder;
		for ( int i = 0; i < source.Names.Length; i++ )
			builder.AddBone( source.Names[i], source.Local[i], source.Parents[i] < 0 ? null : source.Names[source.Parents[i]] );
		// To turn only the bone that aims
		foreach ( var aim in rig.Aims )
			builder.AddBoneMask( aim.Clip, source.Names.Select( ( x, i ) => (Name: x, Weight: i == source.IndexOf( aim.Bone ) ? 1f : 0) ).ToDictionary( x => x.Name, x => x.Weight ) );
		if ( rig.Waist is not null )
		{
			int waist = source.IndexOf( rig.Waist );
			bool Above( int bone ) => bone >= 0 && (bone == waist || Above( source.Parents[bone] ));
			builder.AddBoneMask( RigGraph.Upper, source.Names.Select( ( x, i ) => (Name: x, Weight: Above( i ) ? 1f : 0) ).ToDictionary( x => x.Name, x => x.Weight ) );
		}
		return builder.Create( Path );
	}
}

/// <summary>An animation of a rig.</summary>
internal sealed class RigClip( Rig rig, string clip ) : ResourceLoader<PreyGameMount>
{
	protected override object Load() => Create( Host.GetClip( rig, clip ) );

	protected override async Task<object> LoadAsync()
	{
		var source = Host.GetClip( rig, clip );
		if ( !ThreadSafe.IsMainThread )
			await GameTask.MainThread();
		return Create( source );
	}

	object Create( ClipSource source )
	{
		if ( source is null )
			return null;

		var builder = AnimClip.Builder;
		builder.Skeleton = AnimSkeleton.Load( Host.RigUri( rig, "skeleton.skel" ) );
		builder.FrameRate = source.Rate;
		for ( int f = 0; f < source.Frames.Length; f++ )
			builder.AddFrame( source.Frames[f], source.Motion[f] );
		return builder.Create( Path );
	}
}

/// <summary>
/// How a rig's animations are put together. Standing, walking, running and sprinting are blended by how fast it goes. Over
/// that are a few slots that each play one animation at a time, whichever <see cref="TyphonAnimator"/> says and at the
/// moment it says, taking turns so that one move can blend into the next.
/// </summary>
internal sealed class RigGraph( Rig rig ) : ResourceLoader<PreyGameMount>
{
	public const int Slots = 4;
	public const string Upper = "upper";

	protected override object Load()
		=> Create( CreatureKind.ClipsOf( rig ).ToDictionary( Rig.Name, x => AnimClip.Load( Host.ClipUri( rig, x ) ), StringComparer.OrdinalIgnoreCase ) );

	protected override async Task<object> LoadAsync()
	{
		var clips = new Dictionary<string, AnimClip>( StringComparer.OrdinalIgnoreCase );
		await GameTask.MainThread();
		foreach ( var clip in CreatureKind.ClipsOf( rig ) )
			clips[Rig.Name( clip )] = await AnimClip.LoadAsync( Host.ClipUri( rig, clip ) );
		await GameTask.MainThread();
		return Create( clips );
	}

	object Create( Dictionary<string, AnimClip> clips )
	{
		var gb = new GB().WithSkeleton( AnimSkeleton.Load( Host.RigUri( rig, "skeleton.skel" ) ) );
		var settings = new GB.TimeControlledClipSettings { SampleRootMotion = false };
		GB.Node Play( string clip, GB.Node time ) => gb.TimeControlledClip( clips[Rig.Name( clip )], time, settings );

		// The builder wants every parameter before the first node
		var idle = gb.FloatParameter( "idle", 0, 1 );
		var stride = gb.FloatParameter( "stride", 0, 1 );
		var walk = gb.FloatParameter( "walk", 0, 1 );
		var run = gb.FloatParameter( "run", 0, 1 );
		var sprint = gb.FloatParameter( "sprint", 0, 1 );
		var slot = gb.FloatParameter( "slot", 0, Slots );
		var blend = gb.FloatParameter( "blend", 0, 1 );
		var times = Enumerable.Range( 1, Slots ).Select( x => gb.FloatParameter( $"time{x}", 0, 1 ) ).ToArray();
		var choices = Enumerable.Range( 1, Slots ).Select( x => gb.IdParameter( $"clip{x}" ) ).ToArray();
		var moods = rig.Moods.Select( ( _, i ) => (Weight: gb.FloatParameter( $"mood{i}", 0, 1 ), Time: gb.FloatParameter( $"moodtime{i}", 0, 1 )) ).ToArray();
		var angles = rig.Aims.Select( x => gb.FloatParameter( x.Clip, 0, 1 ) ).ToArray();
		var (aside, back, right) = rig.AllWays ? (gb.FloatParameter( "aside", 0, 1 ), gb.FloatParameter( "back", 0, 1 ), gb.FloatParameter( "right", 0, 1 )) : default;
		var aiming = rig.Aims.Length > 0 ? gb.FloatParameter( "aiming", 0, 1 ) : null;
		var stances = rig.Stances.Select( ( _, i ) => gb.FloatParameter( $"stance{i + 1}", 0, 1 ) ).ToArray();
		var (upper, upperTime, upperClip) = rig.Uppers.Length > 0 ? (gb.FloatParameter( "upper", 0, 1 ), gb.FloatParameter( "uppertime", 0, 1 ), gb.IdParameter( "upperclip" )) : default;
		var (look, lookPitch, lookYaw) = rig.Looks.Length > 0 ? (gb.FloatParameter( "look", 0, 1 ), gb.FloatParameter( "lookpitch", -90, 90 ), gb.FloatParameter( "lookyaw", -180, 180 )) : default;
		var (point, pointPitch, pointYaw) = rig.Points.Length > 0 ? (gb.FloatParameter( "point", 0, 1 ), gb.FloatParameter( "pointpitch", -90, 90 ), gb.FloatParameter( "pointyaw", -180, 180 )) : default;

		GB.Node Go( string gait, bool allWays = true ) => !rig.AllWays || !allWays ? Play( gait, stride ) : gb.Blend( gb.Blend( Play( gait, stride ), Play( Rig.Way( gait, "Backward" ), stride ), back ),
			gb.Blend( Play( Rig.Way( gait, "Left" ), stride ), Play( Rig.Way( gait, "Right" ), stride ), right ), aside );

		var pose = Play( rig.Idle, idle );
		if ( rig.Walk is not null )
			pose = gb.Blend( pose, Go( rig.Walk ), walk );
		if ( rig.Run is not null )
			pose = gb.Blend( pose, Go( rig.Run ), run );
		if ( rig.Sprint is not null )
			pose = gb.Blend( pose, Go( rig.Sprint ), sprint );
		for ( int i = 0; i < moods.Length; i++ )
			pose = gb.Blend( pose, Play( rig.Moods[i], moods[i].Time ), moods[i].Weight );
		for ( int i = 0; i < stances.Length; i++ )
		{
			var held = gb.Blend( Play( rig.Stances[i].Idle, idle ), Go( rig.Stances[i].Walk ), walk );
			if ( rig.Stances[i].Run is { } runs )
				held = gb.Blend( held, Go( runs, rig.Stances[i].RunsAllWays ), run );
			pose = gb.Blend( pose, held, stances[i] );
		}

		var machine = gb.StateMachine();
		var states = new List<SMB.State> { machine.AddState( pose ) };
		for ( int i = 0; i < Slots; i++ )
		{
			var options = clips.Where( x => x.Value.IsValid() && !rig.Aims.Any( y => y.Clip == x.Key ) ).Select( x => (x.Key, gb.TimeControlledClip( x.Value, times[i], settings )) ).ToArray();
			states.Add( machine.AddState( gb.IdBasedSelector( choices[i], options ) ) );
		}

		for ( int to = 0; to < states.Count; to++ )
		{
			for ( int from = 0; from < states.Count; from++ )
			{
				if ( from == to )
					continue;
				var transition = machine.CreateTransition( states[to], new GB.TransitionSettings { Duration = 0.15f, DurationOverride = blend, CanBeForced = true } );
				machine.AddTransition( states[from], states[to], transition,
					new SMB.TransitionRouteSettings { Condition = gb.Compare( slot, GB.FloatComparison.NearEqual, to, 0.25f ), CanBeForced = true } );
			}
		}

		machine.SetDefaultState( states[0] );
		var whole = machine.Build();
		if ( rig.IsPerson )
		{
			GB.Node person = whole;
			if ( rig.Uppers.Length > 0 )
			{
				var options = rig.Uppers.Select( Rig.Name ).Where( x => clips[x].IsValid() ).Select( x => (x, gb.TimeControlledClip( clips[x], upperTime, settings )) ).ToArray();
				var over = gb.Layers( person );
				over.AddLayer( gb.IdBasedSelector( upperClip, options ), new GB.LayerSettings { Weight = upper, BoneMask = gb.BoneMask( Upper ) } );
				person = over;
			}
			var source = Host.GetSource( rig );
			GB.Node Turned( GB.Node of, (string Bone, float Part)[] by, Rotation ahead, GB.Node pitch, GB.Node yaw, GB.Node weight ) => gb.LookAt( of, pitch, yaw, new GB.LookAtSettings
			{
				ReferenceBone = by[0].Bone, ReferenceRotation = ahead.Inverse.Normal,
				Bones = by.Select( x => new GB.LookAtBone( x.Bone, x.Part ) ).ToArray(), Weight = weight, YawLimit = 80, PitchLimit = 60,
			} );
			if ( rig.Points.Length > 0 )
				// What they hold points ahead as they aim, however much they lean into that
				person = Turned( person, rig.Points, source.TurnedIn( Host.Files, rig.AddedTo, source.IndexOf( rig.Points[0].Bone ) ), pointPitch, pointYaw, point );
			if ( rig.Looks.Length > 0 )
				// Ahead for the head is where the whole of them faces, as they rest
				person = Turned( person, rig.Looks, source.Bind[source.IndexOf( rig.Looks[0].Bone )].Rotation, lookPitch, lookYaw, look );
			return gb.Create( person, Path );
		}
		if ( rig.Aims.Length == 0 )
			return gb.Create( whole, Path );

		// Whatever it does, it aims over that
		var layers = gb.Layers( whole );
		for ( int i = 0; i < rig.Aims.Length; i++ )
			layers.AddLayer( gb.Pose( clips[rig.Aims[i].Clip], angles[i] ), new GB.LayerSettings { Weight = aiming, BoneMask = gb.BoneMask( rig.Aims[i].Clip ) } );
		return gb.Create( layers, Path );
	}
}
