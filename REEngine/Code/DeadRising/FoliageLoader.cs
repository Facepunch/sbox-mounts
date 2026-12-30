using Sandbox;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace REEngine.DeadRising;

internal sealed class FoliageLoader( MapSource source, MapMaterialLoader materials, MapModelLoader models )
{
	readonly HashSet<SceneFile.Instance> plants = new();

	internal void Add( SceneFile.Instance instance )
	{
		if ( instance.Path.EndsWith( ".stmesh" ) ) plants.Add( instance );
		if ( !instance.Path.EndsWith( ".fol" ) ) return;
		var bytes = source.Read( instance.Path + ".230913255" );
		foreach ( var plant in Foliage.Read( bytes, instance.Placement ) ) plants.Add( plant );
	}

	internal void Build( GameObject root, Vector3 center, string prefix )
	{
		int id = 0;
		foreach ( var group in plants.GroupBy( p => (p.Path, p.Material) ) )
		{
			var (mesh, material) = group.Key;
			var levels = mesh.EndsWith( ".stmesh" ) ? Tree( mesh, material, $"{prefix}_tree_{id++}" ) : [models.Get( mesh, material )];
			var plot = new GameObject( root, true, Path.GetFileNameWithoutExtension( mesh ) );
			var renderer = plot.AddComponent<Planting>();
			renderer.Models = levels;
			renderer.Instances = group.Select( p => p.Placement.Local( center ) ).ToArray();
		}
	}

	Model[] Tree( string file, string material, string name )
	{
		var data = new AssetData( source.Read( file + ".240405143" ) );
		var tree = new TreeMesh( data );
		var surfaces = source.Surfaces( material );
		var levels = new Model[tree.Levels.Count];
		for ( int level = 0; level < levels.Length; ++level )
		{
			var builder = Model.Builder.WithName( $"{name}_{level}" );
			foreach ( var draw in tree.Levels[level] )
			{
				var vertices = new SimpleVertex[draw.Vertices];
				var points = new Vector3[vertices.Length];
				var indices = new int[draw.Count];
				for ( int i = 0; i < indices.Length; ++i )
					indices[i] = data.U16( draw.Index + 2 * i );
				for ( int i = 0; i < vertices.Length; ++i )
				{
					// Two packed half4 values store the normal and wind
					// positions. Their fourth components carry U and V.
					int start = draw.Start + 16 * i;
					float F( int offset ) => (float)BitConverter.ToHalf( data.Bytes, start + offset );
					var point = new Vector3( F( 4 ), F( 0 ), F( 2 ) ) * MapPlacement.Inches;
					var uv = new Vector2( F( 6 ), F( 14 ) );
					if ( !float.IsFinite( point.LengthSquared + uv.LengthSquared ) )
						throw new InvalidDataException( "Invalid SpeedTree vertex." );
					points[i] = point;
					vertices[i] = new SimpleVertex( point, Vector3.Up, Vector3.Forward, uv );
				}
				var mesh = new Mesh( materials.Get( surfaces[draw.Material] ) );
				mesh.CreateVertexBuffer( vertices.Length, vertices );
				mesh.CreateIndexBuffer( indices.Length, indices );
				mesh.Bounds = BBox.FromPoints( points );
				builder.AddMesh( mesh );
			}
			levels[level] = builder.Create();
		}
		return levels;
	}
}

// Group nearby instances of the same species. Select an authored level
// of detail per group instead of rendering a full tree for every sapling.
[Hide]
public sealed class Planting : Component, Component.ExecuteInEditor
{
	[Property] public Model[] Models { get; set; }
	[Property] public Transform[] Instances { get; set; }

	readonly List<SceneCustomObject> cells = new();
	Transform last;

	protected override void OnPreRender()
	{
		if ( !Graphics.IsAvailable || Models is not { Length: > 0 } || Instances is not { Length: > 0 } ) return;
		if ( cells.Count > 0 && WorldTransform == last ) return;
		Clear();
		last = WorldTransform;
		float cellSize = Instances.Length > 10000 ? 3600 : 1400;
		foreach ( var group in Instances.GroupBy( t => (MathF.Floor( t.Position.x / cellSize ), MathF.Floor( t.Position.y / cellSize )) ) )
		{
			var points = group.Select( p => last.ToWorld( p ) ).ToArray();
			var extent = Models[0].Bounds.Size.Length * points.Max( p => MathF.Max( p.Scale.z, MathF.Max( p.Scale.x, p.Scale.y ) ) );
			var region = BBox.FromPoints( points.Select( p => p.Position ).ToArray() );
			var cell = new SceneCustomObject( Scene.SceneWorld ) { Bounds = region.Grow( extent ) };
			cell.Flags.IsOpaque = true;
			cell.Flags.IsTranslucent = false;
			cell.RenderOverride = obj =>
			{
				float distance = Math.Max( 0, Graphics.CameraPosition.Distance( region.Center ) - region.Size.Length * 0.5f );
				if ( distance > Math.Clamp( extent * 18, 2200, 14500 ) ) return;
				float ratio = distance / Math.Max( extent, 24 );
				int level = Math.Clamp( (int)(ratio - 1), 0, Models.Length - 1 );
				for ( int i = 0; i < points.Length; i += 800 )
					Graphics.DrawModelInstanced( Models[level], points.AsSpan( i, Math.Min( 800, points.Length - i ) ), obj.Attributes );
			};
			cells.Add( cell );
		}
	}

	void Clear()
	{
		foreach ( var cell in cells ) cell.Delete();
		cells.Clear();
	}

	protected override void OnDisabled() => Clear();
}
