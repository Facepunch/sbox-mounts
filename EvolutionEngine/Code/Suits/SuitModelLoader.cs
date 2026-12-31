using System;

namespace EvolutionEngine;

/// <summary>Builds a Warframe on the skeleton of a player, so that it can take the place of any player's model.</summary>
internal sealed class SuitModelLoader( SuitDefinition definition ) : ResourceLoader<WarframeMount>
{
	const string Body = "models/citizen_human/human.vmdl";

	/// <summary>Bone indices of vertices are bytes.</summary>
	const int MaxBones = 256;

	/// <summary>A model does not keep its materials alive.</summary>
	Material[] _materials;

	protected override object Load()
	{
		var target = Model.Load( Body );
		if ( target is null || target.IsError ) throw new InvalidDataException( $"{Path} needs {Body}" );
		if ( target.BoneCount > MaxBones ) throw new InvalidDataException( $"{Body} has {target.BoneCount} bones" );
		var rig = new NpcRig( NpcBlueprint.OfModels( definition.Title, definition.Meshes ), x => (Host.ModelHeaders.Read( x ), Host.ModelBodies.Read( x ), Host.ModelDetails.Read( x )) );
		var fit = new SuitFit( rig.Bones, rig.BindPose.Select( x => NpcModelLoader.ToTransform( x ).Position ).ToArray(),
			target.Bones.AllBones.Select( x => (x.Name, target.GetBoneTransform( x.Name ).Position) ).ToList() );

		var builder = Model.Builder.WithName( Path );
		foreach ( var bone in target.Bones.AllBones )
		{
			var bind = target.GetBoneTransform( bone.Name );
			builder.AddBone( bone.Name, bind.Position, bind.Rotation, bone.Parent?.Name );
		}
		PlayerBody.Copy( target, builder );

		var materials = new Dictionary<string, Material>();
		var bounds = new List<BBox>();
		foreach ( var part in rig.Parts )
		{
			var key = part.Material ?? "";
			if ( !materials.TryGetValue( key, out var material ) ) materials[key] = material = ModelLoader.LoadMaterial( Host, "/", part.Material );
			for ( int lod = 0; lod < EvolutionEngine.Formats.ModelData.LodCount; lod++ )
			{
				var (source, indices) = part.ReadLod( lod );
				if ( indices.Count == 0 ) continue;
				var vertices = source.Select( x =>
				{
					var vertex = NpcModelLoader.ToVertex( x );
					fit.Apply( ref vertex, x );
					return vertex;
				} ).ToList();
				bounds.Add( NpcModelLoader.AddMesh( builder, material, vertices, indices, lod ) );
			}
		}
		if ( bounds.Count == 0 ) throw new InvalidDataException( $"{Path} has no geometry" );
		_materials = materials.Values.ToArray();
		var all = bounds[0];
		foreach ( var box in bounds ) all = all.AddBBox( box );
		return builder.WithViewBounds( all ).Create();
	}

	protected override void Shutdown()
	{
		_materials = null;
		base.Shutdown();
	}
}
