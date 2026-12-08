using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Postal2.Npcs;

internal sealed class DeathGraph( string model, string sequence, string coreAnimation, float rate ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = $"mount://{Host.Ident}/{model}";
		var clipName = sequence;
		if ( !Host.HasSequence( path, sequence ) )
		{
			if ( coreAnimation is null || !Host.HasSequence( path, sequence, coreAnimation ) ) return null;
			clipName = $"{coreAnimation}/{sequence}";
		}
		var clip = Clip.Load( $"{path}/{clipName}.anim" );
		if ( clip is null ) return null;
		var builder = new GraphBuilder().WithSkeleton( clip.Skeleton );
		return builder.Create( builder.Clip( clip, new() { Speed = rate, Looping = false, SampleRootMotion = false } ), Path );
	}
}
