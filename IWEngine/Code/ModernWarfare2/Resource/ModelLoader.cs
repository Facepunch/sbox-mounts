using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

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
		var bones = source.Model.Bones is { Length: > 1 } own ? own.Places() : [];
		if ( bones.Length > 0 ) ModelShapes.AddBones( builder, bones );
		if ( IsArms ) AddArms( builder, source.Model.Bones, source.Pieces );
		else foreach ( var piece in source.Pieces ) builder.AddMesh( piece.ToMesh( Host.Materials ) );
		if ( BodyHitboxes.HasHead( bones ) ) Limbs.AddBody( builder, bones, source.Pieces, BodyHitboxes.Measure( bones, source.Pieces ) );
		else ModelShapes.AddShape( builder, source.Pieces );
		return builder.Create();
	}

	bool IsArms => modelName.StartsWith( "viewhands_", StringComparison.OrdinalIgnoreCase ) || modelName.Equals( GunKind.Arms, StringComparison.OrdinalIgnoreCase );

	void AddArms( ModelBuilder builder, ZoneBone[] bones, ModelPiece[] pieces )
	{
		var left = new bool[bones.Length];
		for ( int i = 0; i < bones.Length; i++ ) left[i] = bones[i].Parent >= 0 && left[bones[i].Parent] || bones[i].Name.EndsWith( "_le", StringComparison.OrdinalIgnoreCase );
		var (same, right) = (Enumerable.Range( 0, bones.Length ).ToArray(), left.Select( x => !x ).ToArray());
		foreach ( var (group, hidden) in new[] { (ViewArms.LeftArm, right), (ViewArms.RightArm, left) } )
		{
			var half = pieces.Select( x => x.Fit( global::Transform.Zero, same, hidden ) ).Where( x => x is not null ).ToArray();
			if ( half.Length == 0 ) continue;
			foreach ( var piece in half ) builder.AddMesh( piece.ToMesh( Host.Materials ), group, 0 );
			builder.AddMesh( half[0].Speck().ToMesh( Host.Materials ), group, 1 );
		}
	}
}
