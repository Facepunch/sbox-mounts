using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>Builds a model from its best level of detail, with its skeleton when it has one.</summary>
sealed class ModelLoader( string zoneName, string modelName ) : ResourceLoader<GameMount>, IPrepared
{
	(ZoneModel Model, ModelPiece[] Pieces)? _prepared;

	/// <summary>
	/// Load a model without holding up the game: everything slow is read on a worker thread first. The engine's
	/// own load does it all on the main thread.
	/// </summary>
	public static async Task<Model> LoadPreparedAsync( string path )
	{
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id )?.GetByPath( path ) is IPrepared loader && ResourceLibrary.Get<Model>( path ) is null )
			await loader.Prepare();
		return await Model.LoadAsync( path );
	}

	public async Task Prepare()
	{
		await GameTask.RunInThreadAsync( () =>
		{
			if ( Read() is not { } read ) return;
			foreach ( var piece in read.Pieces ) Host.Materials.Prepare( piece.Material );
			_prepared = read;
		} );
		await GameTask.MainThread();
	}

	/// <summary>Unpack the model. Safe on any thread, but slow.</summary>
	internal (ZoneModel Model, ModelPiece[] Pieces)? Read()
	{
		var zone = Host.GetZone( zoneName );
		return zone.Assets.Models.TryGetValue( modelName, out var model ) ? (model, ModelPiece.Read( zone, model )) : null;
	}

	protected override object Load()
	{
		var read = _prepared ?? Read();
		_prepared = null;
		if ( read is not { Pieces.Length: > 0 } source ) return null;

		var builder = Model.Builder.WithName( Path );
		bool limp = false;
		// Props with a single bone don't need a skeleton
		if ( source.Model.Bones is { Length: > 1 } bones )
		{
			AddBones( builder, bones );
			if ( BodyHitboxes.HasHead( bones ) )
			{
				var limbs = BodyHitboxes.Measure( bones, source.Pieces );
				BodyHitboxes.AddTo( builder, limbs );
				limp = BodyRagdoll.AddTo( builder, bones, limbs );
			}
		}
		if ( IsArms ) AddArms( builder, source.Model.Bones, source.Pieces );
		else foreach ( var piece in source.Pieces ) builder.AddMesh( piece.ToMesh( Host.Materials ) );
		AddShape( builder, source.Pieces, !limp );
		return builder.Create();
	}

	/// <summary>The parts of a model of arms that can be hidden.</summary>
	public const string LeftArm = "left_arm", RightArm = "right_arm";
	bool IsArms => modelName.StartsWith( "viewhands_", StringComparison.OrdinalIgnoreCase ) || modelName.Equals( GunKind.Arms, StringComparison.OrdinalIgnoreCase );

	void AddArms( ModelBuilder builder, ZoneBone[] bones, ModelPiece[] pieces )
	{
		var left = new bool[bones.Length];
		for ( int i = 0; i < bones.Length; i++ ) left[i] = bones[i].Parent >= 0 && left[bones[i].Parent] || bones[i].Name.EndsWith( "_le", StringComparison.OrdinalIgnoreCase );
		var (same, right) = (Enumerable.Range( 0, bones.Length ).ToArray(), left.Select( x => !x ).ToArray());
		foreach ( var (group, hidden) in new[] { (LeftArm, right), (RightArm, left) } )
		{
			var half = pieces.Select( x => x.Fit( global::Transform.Zero, same, hidden ) ).Where( x => x is not null ).ToArray();
			if ( half.Length == 0 ) continue;
			foreach ( var piece in half ) builder.AddMesh( piece.ToMesh( Host.Materials ), group, 0 );
			builder.AddMesh( half[0].Speck().ToMesh( Host.Materials ), group, 1 );
		}
	}

	/// <summary>Both the game and s&amp;box keep the bind pose relative to the model, not the parent bone.</summary>
	public static void AddBones( ModelBuilder builder, ZoneBone[] bones )
	{
		foreach ( var bone in bones )
			builder.AddBone( bone.Name, new Vector3( bone.X, bone.Y, bone.Z ), new Rotation( bone.Qx, bone.Qy, bone.Qz, bone.Qw ).Normal,
				bone.Parent < 0 ? null : bones[bone.Parent].Name );
	}

	/// <summary>In kilograms per cubic unit of the box around it, as most things are hollow.</summary>
	const float Density = 0.005f, Lightest = 2, Heaviest = 2000;
	const int HullRows = 5, HullColumns = 8;
	/// <summary>Points that are closer than this share of the size count as one.</summary>
	const float HullStep = 0.04f;

	/// <summary>The points that stick out the most. The engine drops hulls with too many of them, and what has no shape never falls.</summary>
	static List<Vector3> Outermost( List<Vector3> points )
	{
		var hull = new List<Vector3>();
		float step = BBox.FromPoints( points ).Size.Length * HullStep;
		for ( int row = 0; row < HullRows; row++ )
			for ( int column = 0; column < HullColumns; column++ )
			{
				var way = new Angles( 90f - row * 180f / (HullRows - 1), column * 360f / HullColumns, 0 ).ToRotation().Forward;
				var (best, most) = (Vector3.Zero, float.MinValue);
				foreach ( var point in points )
					if ( Vector3.Dot( point, way ) is var far && far > most ) (best, most) = (point, far);
				if ( points.Count > 0 && hull.All( x => x.Distance( best ) > step ) ) hull.Add( best );
			}
		return hull;
	}

	/// <summary>Give a model something to bump into and to be hit on.</summary>
	public static void AddShape( ModelBuilder builder, ModelPiece[] pieces, bool solid = true )
	{
		var positions = new List<Vector3>();
		var triangles = new List<int>();
		foreach ( var piece in pieces )
		{
			int first = positions.Count;
			positions.AddRange( piece.Vertices.Select( x => x.Position ) );
			triangles.AddRange( piece.Indices.Select( x => first + x ) );
		}
		// Ragdolls have bodies of their own
		if ( solid )
		{
			var hull = Outermost( positions );
			var size = BBox.FromPoints( positions ).Size;
			builder.WithMass( Math.Clamp( size.x * size.y * size.z * Density, Lightest, Heaviest ) );
			builder.AddCollisionHull( hull );
		}
		builder.AddTraceMesh( positions, triangles );
	}
}
