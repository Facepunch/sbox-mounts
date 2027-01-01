namespace IdTech3.jedi;

public sealed partial class GlaSkeleton
{
	/// <summary>Constant root deformation translation removed when mapping GLA animations into the GLM bind origin.</summary>
	public Vector3 AnimationOriginOffset => FindAnimationOriginOffset();

	private Vector3 FindAnimationOriginOffset()
	{
		if ( data == null )
			return Vector3.Zero;
		var roots = Order.Where( i => Bones[i].Parent < 0 ).ToArray();
		if ( roots.Length != 1 )
			return Vector3.Zero;
		int root = roots[0];
		Vector3 Translation( int frame )
		{
			int p = Pool( frameOffset + (frame * Bones.Length + root) * 3 );
			return new Vector3( data.UShort( p + 8 ) / 64f - 512, data.UShort( p + 10 ) / 64f - 512, data.UShort( p + 12 ) / 64f - 512 );
		}

		// Anchor once to the source reference frame. The same translation is applied to every clip/frame,
		// preserving all relative root motion, including vertical motion and small export variations.
		var reference = Translation( 0 );
		return -reference;
	}

	/// <summary>Animated joints in the same model coordinate system as the GLM bind geometry.</summary>
	public Transform[] ModelJointPose( int frame )
	{
		var skin = SkinPose( frame );
		var offset = AnimationOriginOffset;
		return Bones.Select( ( b, i ) =>
		{
			var joint = Compose( skin[i], b.Bind );
			return new Transform( joint.Position + offset, joint.Rotation );
		} ).ToArray();
	}
}
