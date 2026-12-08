using Sandbox.Animation;
using Sandbox.Mounting;

namespace UnrealEngine2.Base;

internal sealed class FixedPoseGraph( string model, string sequence, float frame ) : ResourceLoader<GameMount>
{
	protected override object Load()
	{
		var clip = Clip.Load( $"mount://{Host.Ident}/{model}/{sequence}.anim" );
		if ( clip is null ) return null;
		var builder = new GraphBuilder().WithSkeleton( clip.Skeleton );
		return builder.Create( builder.Pose( clip, new GraphBuilder.PoseSettings { FixedTime = clip.FrameCount > 1 ? frame / (clip.FrameCount - 1) : 0 } ), Path );
	}
}
