using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// BuildPickups owns the static Dfob displays. Blok owns the shields below.
	internal void BuildCityObjects( int number, PcMeshes meshes, GameObject world, string name, bool sewer = false )
	{
		var models = new Dictionary<int, Model>();
		GameObject Place( int index, Vector3 position, float yaw, int shared )
		{
			if ( !models.TryGetValue( shared, out var model ) )
				models[shared] = model = meshes.BuildModel( $"{name}/detail{index}", DetailParts( shared ) );
			var obj = new GameObject( true, $"City Dfob {index}" ) { Parent = world };
			obj.LocalPosition = position * meshes.Units;
			obj.LocalRotation = Rotation.FromYaw( yaw );
			obj.AddComponent<ModelRenderer>().Model = model;
			return obj;
		}
		if ( number != 25 ) return;

		// Sewer Blok records bind a separate model via +264 and the
		// Dfob back-reference. Initially stopped with their authored pose.
		var groups = ReadGroups();
		var blocks = groups.Find( g => g.Type == 0x426c6f6b );
		Require( blocks.Count == 3 && blocks.Stride == 272 );
		var shields = new ModelRenderer[blocks.Count];
		int geometryRoot = 0;
		for ( int i = 0; i < blocks.Count; ++i )
		{
			int offset = blocks.Offset + i * blocks.Stride;
			int p = objectOrigin + offset;
			int link = Big( p + 92 );
			var obj = Resolve( groups, link );
			Require( obj.Type == Dfob && Big( objectOrigin + link + 148 ) == offset &&
				Big( objectOrigin + link + 128 ) == Big( p + 264 ) && Big( p + 100 ) == 0x6001 );
			var root = ReadRoot( Big( p + 264 ), Position( p + 76, true ) );
			Require( (root.Translation - root.Placement).Length < 0.0001f && NodeInfo( root.Node ).Count == 1 &&
				Position( root.Node + 20 ) == Vector3.Forward && Position( root.Node + 32 ) == Vector3.Left &&
				Position( root.Node + 44 ) == Vector3.Up );
			int shared = Pointer( Pointer( root.Node + 16 ) );
			if ( i == 0 ) geometryRoot = shared;
			Require( shared == geometryRoot );
			var surface = Place( obj.Index, root.Placement, 0, shared );
			shields[i] = surface.GetComponent<ModelRenderer>( true );
			if ( sewer ) BindBlock( p, obj.Index, surface, meshes.Units );
		}
		BindShields( world, meshes, name, geometryRoot, shields );
	}
}
