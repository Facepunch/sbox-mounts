namespace CreationEngine.Formats;

/// <summary>
/// The bones that a shape is attached to.
/// </summary>
public class NifSkin
{
	/// <summary>Names of the nodes that the vertices' bone indices refer to.</summary>
	public string[] Bones { get; protected set; } = [];

	/// <summary>From the shape's space to each bone's.</summary>
	public NifTransform[] ToBone { get; protected set; } = [];

	/// <summary>
	/// Move a skinned shape to where the skeleton's bones have it.
	/// </summary>
	public void Pose( NifShape shape, NifSkeleton skeleton, string fallbackBone )
	{
		// Anything the skeleton doesn't have moves along with the fallback, or else the root.
		int fallback = Math.Max( skeleton.IndexOf( fallbackBone ), 0 );
		var bones = new int[Bones.Length];
		var transforms = new NifTransform[bones.Length];
		for ( int i = 0; i < bones.Length; i++ )
		{
			int bone = skeleton.IndexOf( Bones[i] );
			bones[i] = bone < 0 ? fallback : bone;
			transforms[i] = bone < 0 ? NifTransform.Identity : skeleton.Bones[bone].World.Combine( ToBone[i] );
		}

		for ( int i = 0; i < shape.Positions.Length; i++ )
		{
			Vector3 position = default, normal = default, u = default, v = default, reflection = default;
			float total = 0;
			foreach ( var (bone, weight) in shape.Weights[i] )
			{
				if ( bone >= bones.Length )
					throw new InvalidDataException( "NIF vertex has an invalid bone." );
				var transform = transforms[bone];
				position += transform.Apply( shape.Positions[i] ) * weight;
				if ( shape.Normals is not null )
					normal += transform.Rotate( shape.Normals[i] ) * weight;
				if ( shape.TangentsU is not null )
				{
					u += transform.Rotate( shape.TangentsU[i] ) * weight;
					v += transform.Rotate( shape.TangentsV[i] ) * weight;
				}
				if ( shape.ReflectionNormals is not null )
					reflection += transform.Rotate( shape.ReflectionNormals[i] ) * weight;
				total += weight;
			}

			if ( total <= 0 )
			{
				shape.Weights[i] = [(fallback, 1)];
				continue;
			}

			shape.Positions[i] = position / total;
			if ( shape.Normals is not null )
				shape.Normals[i] = normal.Normal;
			if ( shape.TangentsU is not null )
				(shape.TangentsU[i], shape.TangentsV[i]) = (u.Normal, v.Normal);
			if ( shape.ReflectionNormals is not null )
				shape.ReflectionNormals[i] = reflection.Normal;
			shape.Weights[i] = shape.Weights[i].Select( x => (bones[x.Bone], x.Weight / total) ).ToArray();
		}
	}
}
