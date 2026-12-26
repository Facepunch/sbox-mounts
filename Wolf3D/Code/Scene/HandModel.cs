using System;
using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace Wolf3D;

// Held weapons and physics pickups share the same mount-owned model and color map.
internal sealed class HandTexture( int tier ) : ResourceLoader<WolfMount>
{
	byte[] pixels;
	Texture texture;
	internal byte[] Pixels => pixels ??= HandArt.Pixels( tier, Host.Pictures, Host.GraphicsArchive );

	protected override object Load()
	{
		if ( IsShutdown || Host?.GraphicsArchive == null ) return null;
		var data = Pixels;
		return texture = Texture.Create( 64, 64 ).WithName( Path )
			.WithPixelSource( output => data.AsSpan().CopyTo( output ) ).Finish();
	}

	protected override void Shutdown()
	{
		texture = null;
		pixels = null;
		base.Shutdown();
	}
}

internal sealed class HandMaterial( string path ) : ResourceLoader<WolfMount>
{
	protected override object Load()
	{
		if ( IsShutdown ) return null;
		var material = Material.Create( Path, "shaders/wolf3d.shader" );
		material.Set( "Color", Texture.Load( path, false ) );
		return material;
	}
}

internal sealed class HandModel( int tier, HandTexture art ) : ResourceLoader<WolfMount>
{
	internal static Rotation InHand( int rank )
	{
		var p = HandArt.Profile( rank );
		var rot = Rotation.FromPitch( p.Pitch );
		var xy = rank < 2 ? new Vector2( -1, 0 ) : new Vector2( p.MuzzleX - p.GripX, p.GripY - p.MuzzleY ).Normal;
		var right = rot.Forward * xy.x + rot.Up * xy.y;
		var up = rot.Forward * xy.y - rot.Up * xy.x;
		return Rotation.LookAt( -right, up );
	}

	// GetDroppedWeaponVoxelFrame uses -Forward, Up and their cross product.
	// Keep the grip at the origin so the held instance only needs a rotation.
	internal static Vector3 Point( int rank, float x, float y, float z )
	{
		var p = HandArt.Profile( rank );
		return new Vector3( p.GripX - x, z * p.Depth, p.GripY - y ) * (p.Size * ClassicMap.Height / 72 / 64);
	}
	protected override object Load()
	{
		if ( IsShutdown || Host?.GraphicsArchive == null ) return null;
		int rank = tier;
		var rgba = art.Pixels;
		var material = Material.Load( $"mount://{Host.Ident}/held/{rank}.vmat" );
		var vertices = new List<Vertex>();
		var indices = new List<int>();
		var bounds = new BBox( Vector3.Zero, Vector3.Zero );
		Vector2 uv = default;
		void Face( Vector3 a, Vector3 b, Vector3 c, Vector3 d )
		{
			var normal = Vector3.Cross( b - a, c - a ).Normal;
			int first = vertices.Count;
			vertices.Add( new Vertex( a, normal, (b - a).Normal, uv ) );
			vertices.Add( new Vertex( b, normal, (b - a).Normal, uv ) );
			vertices.Add( new Vertex( c, normal, (b - a).Normal, uv ) );
			vertices.Add( new Vertex( d, normal, (b - a).Normal, uv ) );
			indices.Add( first ); indices.Add( first + 1 ); indices.Add( first + 2 );
			indices.Add( first ); indices.Add( first + 2 ); indices.Add( first + 3 );
			if ( first == 0 ) bounds = new BBox( a, a );
			bounds = bounds.AddPoint( a ).AddPoint( b ).AddPoint( c ).AddPoint( d );
		}
		for ( int y = 0; y < 64 - HandArt.Profile( rank ).Crop; y++ )
			for ( int x = 0; x < 64; )
			{
				int i = (y * 64 + x) * 4, start = x++;
				if ( rgba[i + 3] == 0 ) continue;
				while ( x < 64 && rgba.AsSpan( i, 4 ).SequenceEqual( rgba.AsSpan( (y * 64 + x) * 4, 4 ) ) ) x++;
				uv = new Vector2( (start + 0.5f) / 64, (y + 0.5f) / 64 );
				var a = Point( rank, start, y, -0.5f ); var b = Point( rank, x, y, -0.5f );
				var c = Point( rank, x, y + 1, -0.5f ); var d = Point( rank, start, y + 1, -0.5f );
				var z = Point( rank, start, y, 0.5f ) - a;
				Face( a, b, c, d ); Face( d + z, c + z, b + z, a + z );
				Face( a, a + z, b + z, b ); Face( b, b + z, c + z, c );
				Face( c, c + z, d + z, d ); Face( d, d + z, a + z, a );
			}
		var mesh = new Mesh( material );
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		mesh.Bounds = bounds;
		return Model.Builder.WithName( Path ).AddMesh( mesh ).Create();
	}
}
