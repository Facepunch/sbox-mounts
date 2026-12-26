using CallOfDuty.Formats;

namespace CallOfDuty;

/// <summary>A model that's read on a worker thread before the engine wants it, so that nothing has to wait.</summary>
abstract class PreparedModel : ResourceLoader<GameMount>
{
	readonly object _lock = new();
	(GameBone[] Bones, ModelPiece[] Pieces)? _read;

	protected abstract (GameBone[] Bones, ModelPiece[] Pieces) Read();
	protected virtual void Complete( ModelBuilder builder, GameBone[] bones, ModelPiece[] pieces ) => Shapes.AddShape( builder, pieces );

	(GameBone[] Bones, ModelPiece[] Pieces) Get()
	{
		lock ( _lock ) return _read ??= Read();
	}

	/// <summary>Load a model of this mount without holding up the game.</summary>
	public static async Task<Model> LoadAsync( string path )
	{
		if ( path is null ) return null;
		if ( Sandbox.Mounting.Directory.Get( GameMount.Id )?.GetByPath( path ) is PreparedModel loader && ResourceLibrary.Get<Model>( path ) is null )
		{
			await GameTask.RunInThreadAsync( () =>
			{
				foreach ( var piece in loader.Get().Pieces ) loader.Host.Materials.Prepare( piece.Look );
			} );
			await GameTask.MainThread();
		}
		return await Model.LoadAsync( path );
	}

	protected override object Load()
	{
		var (bones, pieces) = Get();
		_read = null;
		if ( pieces.Length == 0 ) return null;
		var builder = Model.Builder.WithName( Path );
		// Things with a single bone don't need a skeleton
		if ( bones.Length > 1 ) Shapes.AddBones( builder, bones );
		foreach ( var piece in pieces ) builder.AddMesh( piece.ToMesh( Host.Materials ) );
		Complete( builder, bones, pieces );
		return builder.Create();
	}
}

/// <summary>One of the game's models as it is.</summary>
sealed class ModelLoader( string name ) : PreparedModel
{
	/// <summary>What goes round on it, for vehicles, once it's loaded.</summary>
	internal RollingParts Rolling { get; private set; }

	protected override (GameBone[], ModelPiece[]) Read()
	{
		if ( Host.ReadShape( name ) is not { } shape ) return ([], []);
		var pieces = Host.ReadPieces( shape, BoneSpot.Of( shape.Bones ), null );
		if ( !VehicleKind.IsModel( name ) ) return (shape.Bones, pieces);
		Rolling = RollingParts.Of( shape.Bones, pieces );
		return (Rolling.Bones, Rolling.Pieces);
	}
}

/// <summary>Several models as one, such as a soldier with his helmet and gear.</summary>
/// <param name="lives">Whether it's someone, who can be shot in different places and falls over.</param>
sealed class AssemblyLoader( Func<GameMount, Assembly> build, bool lives ) : PreparedModel
{
	protected override (GameBone[], ModelPiece[]) Read()
	{
		var whole = build( Host );
		return (whole.Bones, whole.Pieces);
	}

	protected override void Complete( ModelBuilder builder, GameBone[] bones, ModelPiece[] pieces )
	{
		if ( !lives )
		{
			base.Complete( builder, bones, pieces );
			return;
		}
		var limbs = BodyHitboxes.Measure( bones, pieces );
		BodyHitboxes.AddTo( builder, limbs );
		Shapes.AddShape( builder, pieces, !BodyRagdoll.AddTo( builder, bones, limbs ) );
	}
}

/// <summary>Bones and something to bump into.</summary>
static class Shapes
{
	/// <summary>s&amp;box wants the bind pose relative to the model, not the parent bone.</summary>
	public static void AddBones( ModelBuilder builder, GameBone[] bones )
	{
		var spots = BoneSpot.Of( bones );
		for ( int i = 0; i < bones.Length; i++ )
			builder.AddBone( bones[i].Name, spots[i].Position.ToVector(), spots[i].Rotation.ToRotation().Normal, bones[i].Parent < 0 ? null : bones[bones[i].Parent].Name );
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
	/// <param name="solid">Ragdolls have bodies of their own.</param>
	public static void AddShape( ModelBuilder builder, ModelPiece[] pieces, bool solid = true )
	{
		var (positions, triangles) = Join( pieces );
		if ( solid )
		{
			var hull = Outermost( positions );
			var size = BBox.FromPoints( positions ).Size;
			builder.WithMass( Math.Clamp( size.x * size.y * size.z * Density, Lightest, Heaviest ) );
			builder.AddCollisionHull( hull );
		}
		builder.AddTraceMesh( positions, triangles );
	}

	public static (List<Vector3> Positions, List<int> Triangles) Join( IEnumerable<ModelPiece> pieces )
	{
		var positions = new List<Vector3>();
		var triangles = new List<int>();
		foreach ( var piece in pieces )
		{
			int first = positions.Count;
			positions.AddRange( piece.Vertices.Select( x => x.Position ) );
			triangles.AddRange( piece.Indices.Select( x => first + x ) );
		}
		return (positions, triangles);
	}
}
