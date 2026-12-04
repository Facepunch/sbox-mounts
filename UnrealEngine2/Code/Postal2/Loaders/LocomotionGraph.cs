using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class LocomotionGraph( string model, float walkSpeed, float runSpeed, string idleName,
	string walkName, string runName, float walkRate, float runRate, string coreAnimation ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{model}";
		var idle = LoadClip( idleName );
		if ( idle is null ) return null;
		var builder = new GraphBuilder().WithSkeleton( idle.Skeleton );
		var speed = walkName is null ? default : builder.FloatParameter( "move_groundspeed", 0, runSpeed );
		var rest = builder.Clip( idle, new() { SampleRootMotion = false } );
		if ( walkName is null ) return builder.Create( rest, Path );
		var walk = LoadClip( walkName );
		var run = LoadClip( runName );
		if ( walk is null || run is null ) return null;
		var motion = builder.BlendSpace( speed, looping: true );
		motion.Add( 0, rest );
		motion.Add( walkSpeed, builder.Clip( walk, new() { SampleRootMotion = false, Speed = walkRate } ) );
		motion.Add( runSpeed, builder.Clip( run, new() { SampleRootMotion = false, Speed = runRate } ) );
		return builder.Create( motion, Path );

		Clip LoadClip( string name )
		{
			var set = coreAnimation is null || Host.HasSequence( path, name ) ? "" : $"{coreAnimation}/";
			return Clip.Load( $"{path}/{set}{name}.anim" );
		}
	}
}
