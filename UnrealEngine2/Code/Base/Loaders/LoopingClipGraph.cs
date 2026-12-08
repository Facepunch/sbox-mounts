using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Base;

internal sealed class LoopingClipGraph( string model, string sequence ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var path = model is null ? Parent.Path : $"mount://{Host.Ident}/{model}";
		var clip = Clip.Load( $"{path}/{sequence}.anim" );
		if ( clip is null ) return null;
		var graph = new GraphBuilder().WithSkeleton( clip.Skeleton );
		return graph.Create( graph.Clip( clip, new() { Looping = true, SampleRootMotion = false } ), Path );
	}
}
