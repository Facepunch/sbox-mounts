using IWEngine.WorldAtWar.Formats;

namespace IWEngine.WorldAtWar;

/// <summary>Builds a model from its best level of detail, with its skeleton when it has one.</summary>
sealed class ModelLoader( string zoneName, string modelName ) : ResourceLoader<GameMount>, IPrepared
{
	(ZoneModel Model, ModelPiece[] Pieces)? _prepared;

	public async Task Prepare()
	{
		await GameTask.RunInThreadAsync( () =>
		{
			if ( Read() is not { } read ) return;
			foreach ( var piece in read.Pieces ) Host.Materials.Prepare( piece.Material );
			if ( read.Model.Bones.Length > 1 ) Host.RigFor( modelName, read.Model.Bones )?.Prepare();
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
		// Props with a single bone don't need a skeleton
		var bones = source.Model.Bones is { Length: > 1 } own ? own : [];
		var places = bones.Places();
		var rig = bones.Length > 0 ? Host.RigFor( modelName, bones ) : null;
		if ( bones.Length > 0 )
		{
			var all = rig?.Complete( bones ) ?? Host.AlignFace( bones );
			ModelShapes.AddBones( builder, all.Places() );
			rig?.AddTo( builder, all );
		}
		foreach ( var piece in source.Pieces ) builder.AddMesh( piece.ToMesh( Host.Materials ) );
		// Heads are models of their own that have no animations
		if ( rig is not null || BodyHitboxes.HasHead( places ) ) Limbs.AddBody( builder, places, source.Pieces, BodyHitboxes.Measure( places, source.Pieces ) );
		else ModelShapes.AddShape( builder, source.Pieces );
		return builder.Create();
	}
}
