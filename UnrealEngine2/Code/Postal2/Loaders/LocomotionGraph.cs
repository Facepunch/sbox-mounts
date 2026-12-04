using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class LocomotionGraph( string model, float walkSpeed, float runSpeed, string idleName,
	string walkName, string runName, float walkRate, float runRate, string coreAnimation, bool humanHits, string[] animalHits, bool dogBite ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{model}";
		var idle = LoadClip( idleName );
		if ( idle is null ) return null;
		var builder = new GraphBuilder().WithSkeleton( idle.Skeleton );
		var speed = walkName is null ? default : builder.FloatParameter( "move_groundspeed", 0, runSpeed );
		var names = animalHits ?? new[] { "s_shotSPINE", "s_shotstomach", "s_shotRTfrontshoulder", "s_shotRTbackshoulder" };
		bool hasHits = (animalHits is null ? humanHits : animalHits.Length > 0) && System.Array.TrueForAll( names, name => Host.HasSequence( path, name ) || Host.HasSequence( path, name, coreAnimation ) );
		var direction = hasHits ? builder.FloatParameter( "hit_direction", 0, 3 ) : default;
		var weight = hasHits ? builder.FloatParameter( "hit_weight", 0, 1 ) : default;
		var biteTrigger = dogBite ? builder.BoolParameter( "bite" ) : default;
		var rest = builder.Clip( idle, new() { SampleRootMotion = false } );
		if ( walkName is null ) return builder.Create( rest, Path );
		var walk = LoadClip( walkName );
		var run = LoadClip( runName );
		if ( walk is null || run is null ) return null;
		var motion = builder.BlendSpace( speed, looping: true );
		motion.Add( 0, rest );
		motion.Add( walkSpeed, builder.Clip( walk, new() { SampleRootMotion = false, Speed = walkRate } ) );
		motion.Add( runSpeed, builder.Clip( run, new() { SampleRootMotion = false, Speed = runRate } ) );
		if ( !hasHits ) return builder.Create( motion, Path );

		GraphBuilder.Node Sample( string name ) => builder.TimeControlledClip( LoadClip( name ), builder.Constant( 0f ), new() { SampleRootMotion = false } );
		GraphBuilder.Node reaction = Sample( names[0] );
		if ( names.Length > 1 )
		{
			var hits = builder.BlendSpace( direction, looping: false ).Add( 0, reaction );
			for ( int i = 1; i < names.Length; i++ ) hits.Add( i, Sample( names[i] ) );
			reaction = hits;
		}
		var pose = builder.Layers( motion ).AddLayer( reaction, new() { BoneMask = humanHits ? builder.BoneMask( "MALE01 spine2" ) : default,
			Weight = weight, IgnoreEvents = true } );
		if ( !dogBite ) return builder.Create( pose, Path );
		var machine = builder.StateMachine();
		var moving = machine.AddState( pose );
		var biting = machine.AddState( builder.Clip( LoadClip( "attack" ), new() { Speed = 1.5f, SampleRootMotion = false, Looping = false } ) );
		machine.AddTransition( moving, biting, biteTrigger, new GraphBuilder.TransitionSettings { Duration = 0.2f } );
		machine.AddTransition( biting, moving, machine.Completed( biting ), new GraphBuilder.TransitionSettings { Duration = 0.1f } );
		return builder.Create( machine.Build(), Path );

		Clip LoadClip( string name )
		{
			var set = coreAnimation is null || Host.HasSequence( path, name ) ? "" : $"{coreAnimation}/";
			return Clip.Load( $"{path}/{set}{name}.anim" );
		}
	}
}
