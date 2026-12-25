using CallOfDuty.Formats;

namespace CallOfDuty;

/// <summary>Wraps a soldier's limbs in boxes, so bullets hit the body and not the air around it.</summary>
static class BodyHitboxes
{
	/// <summary>The bones that get a box, by the game's number for the place. Fingers and the like belong to the nearest of these above them.</summary>
	static string[] Limbs => ["bip01 pelvis", "bip01 spine2", "bip01 head", "bip01 neck", "bip01 l upperarm", "bip01 r upperarm", "bip01 l forearm", "bip01 r forearm", "bip01 l hand", "bip01 r hand",
		"bip01 l thigh", "bip01 r thigh", "bip01 l calf", "bip01 r calf", "bip01 l foot", "bip01 r foot"];
	/// <summary>Share of a limb's points to leave out on each side, as straps stick out.</summary>
	const float Trim = 0.02f;
	const int FewestPoints = 12;

	/// <summary>The size of every limb around its bone.</summary>
	public static Dictionary<string, BBox> Measure( GameBone[] bones, ModelPiece[] pieces )
	{
		var names = Limbs;
		var places = BoneSpot.Of( bones ).Select( x => x.ToTransform() ).ToArray();
		var limbs = bones.Select( ( _, i ) => LimbOf( names, bones, i ) ).ToArray();
		int chest = Array.FindIndex( bones, x => x.Name == "bip01 spine2" ), hips = Array.FindIndex( bones, x => x.Name == "bip01 pelvis" ), belly = Array.FindIndex( bones, x => x.Name == "bip01 spine1" );
		var points = new Dictionary<int, List<Vector3>>();
		foreach ( var piece in pieces.Where( x => x.Skins is not null ) )
			for ( int i = 0; i < piece.Vertices.Length; i++ )
			{
				if ( limbs[piece.Skins[i].Bone0] is not (>= 0 and var limb) ) continue;
				// The belly is a part of both
				if ( limb == hips && belly >= 0 && piece.Vertices[i].Position.z > places[belly].Position.z ) limb = chest;
				if ( !points.TryGetValue( limb, out var own ) ) points[limb] = own = [];
				own.Add( places[limb].PointToLocal( piece.Vertices[i].Position ) );
			}
		return points.Where( x => x.Value.Count >= FewestPoints ).ToDictionary( x => bones[x.Key].Name, x => new BBox( Edge( x.Value, Trim ), Edge( x.Value, 1 - Trim ) ) );
	}

	public static void AddTo( ModelBuilder builder, IReadOnlyDictionary<string, BBox> limbs )
	{
		var set = builder.AddHitboxSet();
		foreach ( var (name, box) in limbs )
		{
			var hitbox = set.AddBox( name, name, box ).WithSurface( "flesh" );
			// Other weapons in Sandbox count hits on boxes with this tag twice
			if ( name is "bip01 head" or "bip01 neck" ) hitbox.AddTag( "head" );
		}
	}

	static int LimbOf( string[] names, GameBone[] bones, int bone )
	{
		while ( bone >= 0 && !names.Contains( bones[bone].Name ) )
		{
			if ( bones[bone].Name.Contains( "spine" ) || bones[bone].Name.StartsWith( "back" ) ) return Array.FindIndex( bones, x => x.Name == "bip01 pelvis" );
			if ( bones[bone].Name.Contains( "clavicle" ) ) return Array.FindIndex( bones, x => x.Name == "bip01 spine2" );
			bone = bones[bone].Parent;
		}
		return bone;
	}

	static Vector3 Edge( List<Vector3> points, float share )
	{
		int at = (int)((points.Count - 1) * share);
		return new( points.Select( p => p.x ).Order().ElementAt( at ), points.Select( p => p.y ).Order().ElementAt( at ), points.Select( p => p.z ).Order().ElementAt( at ) );
	}
}
