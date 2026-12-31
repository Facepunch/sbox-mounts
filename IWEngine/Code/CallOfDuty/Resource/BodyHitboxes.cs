namespace IWEngine.CallOfDuty;

/// <summary>Wraps a soldier's limbs in boxes, so bullets hit the body and not the air around it.</summary>
static class BodyHitboxes
{
	/// <summary>The bones that get a box, by the game's number for the place. Fingers and the like belong to the nearest of these above them.</summary>
	static string[] Limbs => ["bip01 pelvis", "bip01 spine2", "bip01 head", "bip01 neck", "bip01 l upperarm", "bip01 r upperarm", "bip01 l forearm", "bip01 r forearm", "bip01 l hand", "bip01 r hand",
		"bip01 l thigh", "bip01 r thigh", "bip01 l calf", "bip01 r calf", "bip01 l foot", "bip01 r foot"];

	/// <summary>The size of every limb around its bone.</summary>
	public static Dictionary<string, BBox> Measure( BoneAt[] bones, ModelPiece[] pieces )
	{
		var names = Limbs;
		var limbs = bones.Select( ( _, i ) => LimbOf( names, bones, i ) ).ToArray();
		int chest = Array.FindIndex( bones, x => x.Name == "bip01 spine2" ), hips = Array.FindIndex( bones, x => x.Name == "bip01 pelvis" ), belly = Array.FindIndex( bones, x => x.Name == "bip01 spine1" );
		var points = new Dictionary<int, List<Vector3>>();
		foreach ( var piece in pieces.Where( x => x.Skins is not null ) )
			for ( int i = 0; i < piece.Vertices.Length; i++ )
			{
				if ( limbs[piece.Skins[i].Bone0] is not (>= 0 and var limb) ) continue;
				// The belly is a part of both
				if ( limb == hips && belly >= 0 && piece.Vertices[i].Position.z > bones[belly].Place.Position.z ) limb = chest;
				if ( !points.TryGetValue( limb, out var own ) ) points[limb] = own = [];
				own.Add( bones[limb].Place.PointToLocal( piece.Vertices[i].Position ) );
			}
		return IWEngine.Limbs.Measure( bones, points );
	}

	static int LimbOf( string[] names, BoneAt[] bones, int bone )
	{
		while ( bone >= 0 && !names.Contains( bones[bone].Name ) )
		{
			if ( bones[bone].Name.Contains( "spine" ) || bones[bone].Name.StartsWith( "back" ) ) return Array.FindIndex( bones, x => x.Name == "bip01 pelvis" );
			if ( bones[bone].Name.Contains( "clavicle" ) ) return Array.FindIndex( bones, x => x.Name == "bip01 spine2" );
			bone = bones[bone].Parent;
		}
		return bone;
	}
}
