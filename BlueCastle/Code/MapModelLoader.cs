using Sandbox;
using System;
using System.Collections.Generic;
using System.IO;

namespace BlueCastle;

// Merge static draws by material inside a zone or streaming group. Reused
// props are built in local space once and instanced by the scene loader.
internal sealed class MapModelLoader( SharedFaces shared = null, bool first = false )
{
	sealed class Batch
	{
		internal readonly List<SimpleVertex> Vertices = new();
		internal readonly List<Vector3> Points = new();
		internal readonly List<int> Indices = new();
	}

	readonly Dictionary<string, List<Batch>> surfaces = new();

	internal void Add( MapGeometry scene, Placement pose, Func<Draw, int, Vector3, Vector3> skin = null )
	{
		var bytes = scene.Data;
		foreach ( var draw in scene.Draws )
		{
			if ( draw.Shape.StartsWith( "COL_", StringComparison.OrdinalIgnoreCase ) ||
				draw.Shape.StartsWith( "collision", StringComparison.OrdinalIgnoreCase ) ||
				draw.Shape.Equals( "GEO_floatShape", StringComparison.OrdinalIgnoreCase ) ) continue;
			int damage = draw.Shape.IndexOf( "_dmg", StringComparison.OrdinalIgnoreCase );
			if ( damage >= 0 && damage + 4 < draw.Shape.Length && draw.Shape[damage + 4] is >= '1' and <= '9' ) continue;
			var transform = scene.Nodes is not null && scene.Nodes.TryGetValue( draw.Shape, out var node ) ? pose.Combine( node ) : pose;
			string key = draw.Texture ?? "";
			// These effects are drawn additively by the game. Opaque quads would
			// fill the arena with solid walls around every spotlight.
			if ( key.StartsWith( "glower1_cm" ) || key.StartsWith( "flare_blue_cm" ) || key.StartsWith( "lightflare_cm" ) ||
				draw.Shape.Contains( "lightbeam", StringComparison.OrdinalIgnoreCase ) ||
				draw.Shape.Contains( "dummygeo", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !surfaces.TryGetValue( key, out var batches ) ) surfaces[key] = batches = new();
			if ( batches.Count == 0 || batches[^1].Vertices.Count > 60000 ) batches.Add( new() );
			var batch = batches[^1];
			var local = new Dictionary<int, int>();

			int Vertex( int index )
			{
				if ( local.TryGetValue( index, out var result ) ) return result;
				var (x, y, z) = draw.Point( bytes, index );
				var point = Placement.Convert( x, y, z );
				point = skin is null ? transform.Transform( point ) : skin( draw, index, point );
				if ( !float.IsFinite( point.LengthSquared ) ) throw new InvalidDataException( "Invalid scenery vertex." );
				var normal = Vector3.Up;
				if ( draw.Normal.Stride != 0 )
				{
					var (nx, ny, nz) = draw.Direction( bytes, index );
					var direction = new Vector3( nz, nx, ny ) / transform.Scale;
					if ( float.IsFinite( direction.LengthSquared ) && direction.LengthSquared > 1e-8f )
						normal = transform.Rotation * direction.Normal;
				}
				var tangent = Vector3.Cross( MathF.Abs( normal.z ) > 0.9f ? Vector3.Forward : Vector3.Up, normal ).Normal;
				var uv = new Vector2( x, z );
				if ( draw.Uv.Stride != 0 )
				{
					var (u, v) = draw.TexCoord( bytes, index );
					if ( MathF.Abs( u ) < 65536 && MathF.Abs( v ) < 65536 ) uv = new( u, v );
				}

				local[index] = result = batch.Vertices.Count;
				batch.Vertices.Add( new SimpleVertex( point, normal, tangent, uv ) );
				batch.Points.Add( point );
				return result;
			}

			bool flip = transform.Scale.x * transform.Scale.y * transform.Scale.z < 0;
			foreach ( var (a, b, c) in draw.Triangles( bytes ) )
			{
				int ia = Vertex( a ), ib = Vertex( b ), ic = Vertex( c );
				var pa = batch.Points[ia];
				if ( Vector3.Cross( batch.Points[ib] - pa, batch.Points[ic] - pa ).LengthSquared < 1e-10f ) continue;
				if ( shared is not null )
				{
					if ( first ) shared.Add( pa, batch.Points[ib], batch.Points[ic] );
					else if ( shared.Contains( pa, batch.Points[ib], batch.Points[ic] ) ) continue;
				}
				batch.Indices.Add( ia );
				batch.Indices.Add( flip ? ic : ib );
				batch.Indices.Add( flip ? ib : ic );
			}
		}
	}

	internal Model Build( string name, MapMaterialLoader materials, bool solid = true )
	{
		var builder = Model.Builder.WithName( name );
		bool populated = false;
		foreach ( var (key, batches) in surfaces )
		{
			foreach ( var batch in batches )
			{
				if ( batch.Indices.Count == 0 ) continue;
				var mesh = new Mesh( materials.Get( key ) );
				var vertices = batch.Vertices.ToArray();
				var indices = batch.Indices.ToArray();
				var points = batch.Points.ToArray();
				mesh.CreateVertexBuffer( vertices.Length, vertices );
				mesh.CreateIndexBuffer( indices.Length, indices );
				mesh.Bounds = BBox.FromPoints( points );
				builder.AddMesh( mesh );
				if ( solid && !key.Contains( "decal" ) && !key.Contains( "shadow" ) && !key.Contains( "lightbeam" ) &&
					!key.StartsWith( "pan_distanttree" ) && key != "trn_oceanwave_cm" )
					builder.AddCollisionMesh( points, indices );
				populated = true;
			}
		}
		surfaces.Clear();
		return populated ? builder.Create() : null;
	}

	internal static GameObject Place( GameObject root, string name, Model model, Placement pose, bool solid = true )
	{
		if ( model is null ) return null;
		var go = new GameObject( root, true, name );
		go.LocalPosition = pose.Position;
		go.LocalRotation = pose.Rotation;
		go.LocalScale = pose.Scale;
		go.AddComponent<ModelRenderer>().Model = model;
		if ( solid && model.PhysicsBounds.Size.Length > 0 ) go.AddComponent<ModelCollider>().Model = model;
		return go;
	}
}
