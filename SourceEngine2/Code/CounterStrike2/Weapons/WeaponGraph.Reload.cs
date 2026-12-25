using Sandbox.Animation;
using System;
using System.Collections.Generic;
using System.Linq;
using Machine = Sandbox.Animation.GraphBuilder.StateMachineBuilder;

namespace SourceEngine2.CounterStrike2;

sealed partial class WeaponGraph
{
	// Changing speed always follows the input. Only switch takes when the weapon's
	// reload machine has that route. Both clips share normalized magazine progress.
	GraphBuilder.Node MagazineReload( GraphBuilder builder, GraphBuilder.Node pose, Clip normal, Clip quiet,
		GraphBuilder.Node silent, GraphBuilder.Node speed, WeaponBlends blends )
	{
		var reload = builder.StateMachine();
		var standard = reload.AddState( pose );
		var careful = reload.AddState( Slow() );
		reload.SetEntryCondition( careful, silent );
		reload.AddTransition( standard, careful, silent, Match( blends.QuietReload ) );
		var reversible = blends.ResumeReload( out var resume );
		if ( reversible ) reload.AddTransition( careful, standard, builder.Not( silent ), Match( resume ) );
		if ( secondary ) return builder.SpeedScale( reload, speed );

		// The primary rig also owns the handling timeline. Its cuts must never cross
		// a pair of matching cues. The pose can start blending immediately.
		var events = builder.StateMachine();
		var loudEvents = events.AddState( builder.Clip( normal, new() { Looping = false, SampleRootMotion = false } ) );
		var softEvents = events.AddState( Slow() );
		events.SetEntryCondition( softEvents, silent );
		Change( loudEvents, softEvents, normal, quiet, silent );
		if ( reversible ) Change( softEvents, loudEvents, quiet, normal, builder.Not( silent ) );
		var result = builder.Layers( events ).AddLayer( reload, new() { Synchronized = true, IgnoreEvents = true } );
		return builder.SpeedScale( result, speed );

		GraphBuilder.Node Slow() => builder.DurationScale( builder.Clip( quiet, new() { Looping = false, SampleRootMotion = false } ), normal.Duration );

		void Change( Machine.State from, Machine.State to, Clip source, Clip target, GraphBuilder.Node request )
		{
			var ready = new List<GraphBuilder.Node> { request };
			var pending = Cues( target ).ToList();
			foreach ( var (name, a) in Cues( source ) )
			{
				var index = pending.FindIndex( cue => cue.Name == name );
				if ( index < 0 ) continue;
				var b = pending[index].Time;
				pending.RemoveAt( index );
				if ( a == b ) continue;

				var before = Math.Min( a, b );
				var after = Math.Max( a, b );
				ready.Add( builder.Or( At( Machine.TimeComparison.LessThan, before ), At( Machine.TimeComparison.GreaterThan, after ) ) );
			}
			ready.Add( builder.Not( builder.IdEventCondition( ["WPN_DROP_MAG"], settings: new() { SourceState = from } ) ) );
			events.AddTransition( from, to, builder.And( ready.ToArray() ), Match( default ) );

			GraphBuilder.Node At( Machine.TimeComparison comparison, float value ) => events.TimeCondition( from, new()
			{
				Type = Machine.TimeComparisonType.PercentageThroughState, Comparison = comparison, Value = value
			} );
		}

		static IEnumerable<(string Name, float Time)> Cues( Clip clip )
		{
			foreach ( var cue in clip.GetEvents<Base.ClipEvent>() )
			{
				if ( cue.Data.Name == "CNmSoundEvent" ) yield return (WeaponModel.Field( cue.Data, "m_name" ), cue.StartTime / clip.Duration);
				else if ( WeaponModel.IsMagazineDrop( cue.Data ) ) yield return (null, cue.StartTime / clip.Duration);
			}
		}

		static GraphBuilder.TransitionSettings Match( WeaponBlends.Blend blend ) => new()
		{
			TimeMode = GraphBuilder.TransitionTimeMode.MatchSourceTime,
			SyncMatch = GraphBuilder.TransitionSyncMatch.EventPercentage | GraphBuilder.TransitionSyncMatch.EventIndex,
			Duration = blend.Duration,
			BlendEasing = blend.Easing
		};
	}

	// The player, weapon and viewmodel all repeat the insertion interval of their own clip.
	internal sealed class ShellReload( GraphBuilder builder, Clip source )
	{
		Machine.State idle, intro, start, repeat, finish;

		// A late reload cancellation must never cut off a shot already in progress.
		internal bool Allows( ActionState from, Machine.State to ) => to != idle || from.Name == "Reload";

		readonly GraphBuilder.Node loading = builder.BoolParameter( "b_reloading" );
		readonly GraphBuilder.Node remaining = Marker( source, "WPN_RELOAD_1SHELL" ).Duration > 0
			? builder.FloatParameter( "shells_needed" ) : null;

		readonly ClipEvent<Base.ClipEvent> loop = Marker( source, "WPN_RELOAD_LOOP" );
		readonly ClipEvent<Base.ClipEvent> outro = Marker( source, "WPN_RELOAD_OUTRO" );

		internal bool Add( Machine machine, Machine.State rest,
			List<ActionState> states,
			GraphBuilder.Node trigger, GraphBuilder.Node speed, Clip clip, Clip crouch = null, GraphBuilder.Node duck = null,
			Clip quiet = null, GraphBuilder.Node weight = null )
		{
			if ( loop.Duration <= 0 || outro.StartTime <= 0 ) return false;

			idle = rest;
			Machine.State State()
			{
				GraphBuilder.Node Sample( Clip track ) => builder.Clip( track, new() { Looping = false, SampleRootMotion = false } );
				var pose = Sample( clip );
				if ( crouch is not null ) pose = builder.Blend( pose, Sample( crouch ), duck );
				if ( quiet is not null )
					pose = builder.Layers( pose ).AddLayer( Sample( quiet ), new() { Synchronized = true, IgnoreEvents = true, Weight = weight } );
				return machine.AddState( builder.SpeedScale( pose, speed ) );
			}

			intro = State();
			repeat = State();
			finish = State();
			start = remaining is null ? intro : State();
			states.Add( new( intro, trigger, null, "Reload" ) );
			states.Add( new( repeat, null, null, "Reload" ) );
			states.Add( new( finish, null, rest, "Reload" ) );
			if ( start != intro ) states.Add( new( start, null, null, "Reload" ) );
			return true;
		}

		internal void Connect( Machine machine )
		{
			if ( intro is null ) return;

			// Some viewmodels have separate hand and shell poses for the last few rounds.
			var last = Marker( source, "WPN_RELOAD_1SHELL" );
			if ( start != intro )
			{
				var end = At( intro, loop.StartTime );
				LastShells( intro, end );
				machine.AddTransition( intro, repeat, end, Jump( loop.StartTime ) );
			}
			Route( start, repeat );
			Route( repeat, start );

			GraphBuilder.Node At( Machine.State state, float time ) => machine.TimeCondition( state, new()
			{
				Type = Machine.TimeComparisonType.PercentageThroughState,
				Comparison = Machine.TimeComparison.GreaterThanEqual,
				Value = time / source.Duration
			} );

			static GraphBuilder.TransitionSettings Jump( float time ) => new() { Duration = 0, OffsetTimeInSeconds = true, TimeOffset = time };

			void LastShells( Machine.State from, GraphBuilder.Node end )
			{
				for ( int count = 1; ; count++ )
				{
					var section = count == 1 ? last : Marker( source, $"WPN_RELOAD_{count}SHELLS" );
					if ( section.Duration <= 0 ) break;
					var match = builder.Compare( remaining, GraphBuilder.FloatComparison.NearEqual, count );
					machine.AddTransition( from, finish, builder.And( end, match ), Jump( section.StartTime ) );
				}
			}

			void Route( Machine.State from, Machine.State to )
			{
				var end = At( from, loop.StartTime + loop.Duration );
				if ( remaining is not null ) LastShells( from, end );
				machine.AddTransition( from, to, builder.And( end, loading ), Jump( loop.StartTime ) );
				machine.AddTransition( from, finish, end, Jump( outro.StartTime ) );
			}
		}
	}
}
