using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>A model that's read on a worker thread before the engine wants it, so that nothing has to wait.</summary>
abstract class ShapeLoader : ResourceLoader<GameMount>, IPrepared
{
	readonly object _lock = new();
	(GameBone[] Bones, ModelPiece[] Pieces)? _read;

	protected abstract (GameBone[] Bones, ModelPiece[] Pieces) Read();
	protected virtual void Complete( ModelBuilder builder, GameBone[] bones, ModelPiece[] pieces ) => ModelShapes.AddShape( builder, pieces );

	(GameBone[] Bones, ModelPiece[] Pieces) Get()
	{
		lock ( _lock ) return _read ??= Read();
	}

	public async Task Prepare()
	{
		await GameTask.RunInThreadAsync( () =>
		{
			foreach ( var piece in Get().Pieces ) Host.Materials.Prepare( piece.Look );
		} );
		await GameTask.MainThread();
	}

	protected override object Load()
	{
		var (bones, pieces) = Get();
		_read = null;
		if ( pieces.Length == 0 ) return null;
		var builder = Model.Builder.WithName( Path );
		// Things with a single bone don't need a skeleton
		if ( bones.Length > 1 ) ModelShapes.AddBones( builder, bones.Places() );
		foreach ( var piece in pieces ) builder.AddMesh( piece.ToMesh( Host.Materials ) );
		Complete( builder, bones, pieces );
		return builder.Create();
	}
}

/// <summary>One of the game's models as it is.</summary>
sealed class ModelLoader( string name ) : ShapeLoader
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
sealed class AssemblyLoader( Func<GameMount, Assembly> build, bool lives ) : ShapeLoader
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
		var places = bones.Places();
		Limbs.AddBody( builder, places, pieces, BodyHitboxes.Measure( places, pieces ) );
	}
}
