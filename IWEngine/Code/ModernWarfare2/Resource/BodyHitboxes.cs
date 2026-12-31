namespace IWEngine.ModernWarfare2;

/// <summary>Wraps a character's limbs in boxes, so bullets hit the body and not the air around it.</summary>
static class BodyHitboxes
{
	/// <summary>The bones that get a box. Smaller ones such as fingers belong to the nearest of these above them.</summary>
	static string[] Limbs => ["mainroot", "spine4", "head", "neck", "shoulder_le", "shoulder_ri", "elbow_le", "elbow_ri", "wrist_le", "wrist_ri",
		"hip_le", "hip_ri", "knee_le", "knee_ri", "ankle_le", "ankle_ri"];

	/// <summary>The size of every limb around its bone.</summary>
	public static Dictionary<string, BBox> Measure( BoneAt[] bones, ModelPiece[] pieces )
	{
		var names = Limbs;
		var limbs = bones.Select( ( x, i ) => FindLimb( names, bones, i ) ).ToArray();
		// Armor hangs from the hips however high it is, so the torso goes by height
		int hips = Find( bones, "j_mainroot" ), belly = Find( bones, "j_spineupper" ), chest = Find( bones, "j_spine4" ), head = Find( bones, "j_head" );
		int torso( float height ) => head >= 0 && height > bones[head].Place.Position.z ? head : belly >= 0 && chest >= 0 && height > bones[belly].Place.Position.z ? chest : hips;
		var points = new Dictionary<int, List<Vector3>>();
		foreach ( var piece in pieces )
		{
			for ( int i = 0; i < piece.Vertices.Length; i++ )
			{
				if ( piece.Skins is null || limbs[piece.Skins[i].Bone0] is not (>= 0 and var limb) ) continue;
				if ( limb == hips ) limb = torso( piece.Vertices[i].Position.z );
				if ( !points.TryGetValue( limb, out var own ) ) points[limb] = own = [];
				own.Add( bones[limb].Place.PointToLocal( piece.Vertices[i].Position ) );
			}
		}

		return IWEngine.Limbs.Measure( bones, points );
	}

	public static bool HasHead( BoneAt[] bones ) => bones.Any( x => x.Name.Equals( "j_head", StringComparison.OrdinalIgnoreCase ) );

	static int FindLimb( string[] names, BoneAt[] bones, int bone )
	{
		while ( bone >= 0 && !names.Any( x => bones[bone].Name.Equals( "j_" + x, StringComparison.OrdinalIgnoreCase ) ) ) bone = bones[bone].Parent;
		return bone;
	}

	static int Find( BoneAt[] bones, string name ) => Array.FindIndex( bones, x => x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
}
