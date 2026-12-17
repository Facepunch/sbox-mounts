// Ported from thesupersupersigma/rustyAC crates/rustyac-content (kn5.rs), Copyright (c) 2026 thesupersupersigma.
// SPDX-License-Identifier: MIT OR Apache-2.0
#nullable disable
//
// The `.kn5` model file. Layout (all little-endian; a string is an `i32` byte count
// followed by UTF-8 bytes):
//
//   "sc6969"                          6 bytes
//   version            u32            5 or 6 in shipped content; above 5 one more u32 follows
//   texture count      i32
//     active           i32            0: the record ends here (no name, no image)
//     name             string
//     size             u32            then `size` bytes: the image file (DDS, PNG ...) as it is
//   material count     i32
//     name, shader     string, string
//     alpha blend mode u8
//     alpha tested     u8
//     depth mode       i32            from version 5
//     property count   i32            name string, value f32, then 36 bytes (vec2, vec3, vec4)
//     texture count    i32            slot name string (txDiffuse ...), slot i32, texture name string
//   node (recursive)
//     class            i32            0 and 1 plain node, 2 mesh, 3 skinned mesh
//     name             string
//     child count      i32
//     active           u8
//     class 0:  nothing more
//     class 1:  matrix 16 f32         rows; the translation is the fourth row
//     class 2:  cast shadows, visible, transparent (u8 each); vertex count u32; vertices of
//               44 bytes (position 3 f32, normal 3 f32, uv 2 f32, tangent 3 f32); index count
//               u32; indices u16; material u32; from version 3: layer u32, lod in f32, lod out
//               f32; from version 4: bounding sphere centre 3 f32 and radius f32, renderable u8
//     class 3:  cast shadows, visible, transparent; bone count u32 (name string, matrix 16
//               f32); vertex count u32; vertices of 76 bytes (as above, then 4 weights f32 and
//               4 bone indices f32); index count u32; indices u16; material u32; from
//               version 3: layer u32, lod in f32, lod out f32
//     then the children, in order
//
// A node's world matrix is `own * parent` with row vectors (a point is `p * M`). Mesh nodes
// have no matrix of their own. Version 1 files (32-bit indices) are not read.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AssettoCorsa;

/// /// <summary>A name as the file has it: the bytes, untouched. They need not be UTF-8, so names
/// are compared as bytes and only made into text to be shown.</summary>
public sealed class Name : IEquatable<Name>
{
	public byte[] Bytes { get; }

	public Name( byte[] bytes ) => Bytes = bytes;

	public static Name FromString( string text ) => new( Encoding.UTF8.GetBytes( text ) );

	/// <summary>The name as text, for showing it: what is not UTF-8 becomes the replacement character.</summary>
	public string Text => Encoding.UTF8.GetString( Bytes );

	public bool Equals( Name other ) => other is not null && Bytes.SequenceEqual( other.Bytes );
	public override bool Equals( object obj ) => Equals( obj as Name );
	public override int GetHashCode()
	{
		var hash = new HashCode();
		hash.Add( Bytes.Length );
		foreach ( var b in Bytes ) hash.Add( b );
		return hash.ToHashCode();
	}
	public static bool operator ==( Name a, Name b ) => a?.Equals( b ) ?? b is null;
	public static bool operator !=( Name a, Name b ) => !(a == b);
	public override string ToString() => Text;
}

/// <summary>One image stored in the file. The bytes stay in the file until <see cref="Kn5Reader.Texture"/>.</summary>
public sealed class TextureEntry
{
	public Name Name { get; set; }
	public int Active { get; set; }
	/// <summary>Where the image file starts in the kn5.</summary>
	public long Offset { get; set; }
	public uint Size { get; set; }
}

public sealed class ShaderProperty
{
	public Name Name { get; set; }
	public float Value { get; set; }
	public float[] Value2 { get; set; } = new float[2];
	public float[] Value3 { get; set; } = new float[3];
	public float[] Value4 { get; set; } = new float[4];
}

public sealed class TextureMapping
{
	/// <summary>The shader's slot name: <c>txDiffuse</c>, <c>txNormal</c>, <c>txDetail</c> ...</summary>
	public Name Name { get; set; }
	public int Slot { get; set; }
	/// <summary>Name of a <see cref="TextureEntry"/> (of this file, or of another model of the same track).</summary>
	public Name Texture { get; set; }
}

public sealed class Kn5Material
{
	public Name Name { get; set; }
	public Name Shader { get; set; }
	/// <summary>0 opaque, 1 alpha blend, 2 alpha to coverage</summary>
	public byte AlphaBlendMode { get; set; }
	public bool AlphaTested { get; set; }
	/// <summary>0 normal, 1 no depth write, 2 no depth test</summary>
	public int DepthMode { get; set; }
	public List<ShaderProperty> Properties { get; set; } = new();
	public List<TextureMapping> Textures { get; set; } = new();

	/// <summary>The texture in the slot named <c>txDiffuse</c>, if any.</summary>
	public Name DiffuseTexture() =>
		Textures.FirstOrDefault( t => t.Name == Name.FromString( "txDiffuse" ) )?.Texture;

	/// <summary>The first property with this name, if any.</summary>
	public ShaderProperty Property( string name ) =>
		Properties.FirstOrDefault( p => p.Name.Text == name );
}

public enum NodeClass
{
	/// <summary>1: a transform with children (0: no matrix).</summary>
	Base,
	/// <summary>2: a static mesh.</summary>
	Mesh,
	/// <summary>3: a mesh with bones.</summary>
	SkinnedMesh,
}

/// <summary>The mesh of a node. Vertices and indices stay in the file until read.</summary>
public sealed class MeshInfo
{
	public bool CastShadows { get; set; }
	public bool IsVisible { get; set; }
	public bool IsTransparent { get; set; }
	public uint VertexCount { get; set; }
	public long VertexOffset { get; set; }
	/// <summary>44 for a mesh, 76 for a skinned mesh; the first 44 bytes are the same.</summary>
	public uint VertexStride { get; set; }
	public uint IndexCount { get; set; }
	public long IndexOffset { get; set; }
	public uint MaterialId { get; set; }
	public uint Layer { get; set; }
	public float LodIn { get; set; }
	public float LodOut { get; set; }
	public float[] BoundingCentre { get; set; } = new float[3];
	public float BoundingRadius { get; set; }
	public bool IsRenderable { get; set; } = true;
	/// <summary>Skinned meshes only: the bones (name, 4x4 row-major matrix).</summary>
	public List<(Name Name, float[][] Matrix)> Bones { get; set; } = new();
}

public sealed class Node
{
	public NodeClass Class { get; set; }
	public Name Name { get; set; }
	public bool Active { get; set; }
	/// <summary>Index into <see cref="Kn5.Nodes"/>, or -1 for the root.</summary>
	public int Parent { get; set; } = -1;
	/// <summary>Indices into <see cref="Kn5.Nodes"/>, in file order.</summary>
	public List<int> Children { get; set; } = new();
	/// <summary>The node's own matrix; the identity for meshes.</summary>
	public float[][] Matrix { get; set; }
	public MeshInfo Mesh { get; set; }
}

/// <summary>One vertex record as stored: position, normal, uv, tangent, and (skinned only)
/// four weights and four bone indices as f32. Plain records carry zero weights/indices.</summary>
public sealed class Kn5Vertex
{
	public float[] Position { get; } = new float[3];
	public float[] Normal { get; } = new float[3];
	public float[] Uv { get; } = new float[2];
	public float[] Tangent { get; } = new float[3];
	public float[] Weights { get; } = new float[4];
	public float[] BoneIndices { get; } = new float[4];
}

/// <summary>The structure of a kn5 file. <c>Nodes[0]</c> is the root; the list is in file
/// order, which is depth-first with every node before its children.</summary>
public sealed class Kn5
{
	public uint Version { get; set; }
	/// <summary>From version 6: the DLC key that follows the version (0 in ordinary content).</summary>
	public uint DlcKey { get; set; }
	public List<TextureEntry> Textures { get; set; } = new();
	public List<Kn5Material> Materials { get; set; } = new();
	public List<Node> Nodes { get; set; } = new();

	/// <summary>First texture entry with this byte-equal name, in file order, else null.</summary>
	public TextureEntry FindTexture( Name name ) =>
		Textures.FirstOrDefault( t => t.Name == name );
}

public static partial class Kn5IO
{
	public const uint VertexStride = 44;
	public const uint SkinnedVertexStride = 76;

	public static float[][] Identity() => new[]
	{
		new[] { 1f, 0f, 0f, 0f }, new[] { 0f, 1f, 0f, 0f },
		new[] { 0f, 0f, 1f, 0f }, new[] { 0f, 0f, 0f, 1f },
	};

	/// <summary><c>a * b</c> for row vectors: first <c>a</c>, then <c>b</c>.</summary>
	public static float[][] Mul( float[][] a, float[][] b )
	{
		var o = new float[4][];
		for ( int i = 0; i < 4; i++ )
		{
			o[i] = new float[4];
			for ( int j = 0; j < 4; j++ )
				for ( int k = 0; k < 4; k++ )
					o[i][j] += a[i][k] * b[k][j];
		}
		return o;
	}

	/// <summary>The node's matrix in the model: its own and those of all its parents.</summary>
	public static float[][] WorldMatrix( Kn5 kn5, int node )
	{
		var m = kn5.Nodes[node].Matrix;
		var at = kn5.Nodes[node].Parent;
		while ( at >= 0 )
		{
			m = Mul( m, kn5.Nodes[at].Matrix );
			at = kn5.Nodes[at].Parent;
		}
		return m;
	}

	/// <summary><c>p * M</c> for a row-vector matrix (affine; no homogeneous divide).</summary>
	public static float[] TransformPoint( float[][] m, float[] p )
	{
		var o = new float[3];
		for ( int j = 0; j < 3; j++ )
			for ( int i = 0; i < 3; i++ )
				o[j] += p[i] * m[i][j];
		o[0] += m[3][0]; o[1] += m[3][1]; o[2] += m[3][2];
		return o;
	}

	/// <summary>Rotate a direction by the upper 3x3 of a row-vector matrix (translation ignored).</summary>
	public static float[] TransformDirection( float[][] m, float[] p )
	{
		var o = new float[3];
		for ( int j = 0; j < 3; j++ )
			for ( int i = 0; i < 3; i++ )
				o[j] += p[i] * m[i][j];
		return o;
	}

	sealed class Scanner
	{
		readonly BinaryReader reader;
		readonly Stream stream;
		public long Position => stream.Position;
		public long Length => stream.Length;

		public Scanner( Stream stream )
		{
			if ( !stream.CanSeek ) throw new InvalidDataException( "kn5 stream must be seekable" );
			this.stream = stream;
			reader = new BinaryReader( stream, Encoding.UTF8, leaveOpen: true );
		}

		public byte[] Bytes( int n )
		{
			var b = reader.ReadBytes( n );
			if ( b.Length < n ) throw Bad( $"unexpected end of file at byte {Position}" );
			return b;
		}
		public byte U8() => reader.ReadByte();
		public uint U32() => reader.ReadUInt32();
		public int I32() => reader.ReadInt32();
		public float F32() => reader.ReadSingle();

		public int Count( string what )
		{
			var at = Position;
			var n = I32();
			if ( n < 0 || n > Length ) throw Bad( $"{what} count {n} at byte {at}" );
			return n;
		}

		public Name String()
		{
			var n = Count( "string byte" );
			return new Name( Bytes( n ) );
		}

		public float[][] Matrix()
		{
			var m = new float[4][];
			for ( int i = 0; i < 4; i++ )
			{
				m[i] = new float[4];
				for ( int j = 0; j < 4; j++ ) m[i][j] = F32();
			}
			return m;
		}

		public void Skip( long n )
		{
			if ( n < 0 || Position + n > Length ) throw Bad( $"a block of {n} bytes at byte {Position} runs past the end of the file" );
			stream.Seek( n, SeekOrigin.Current );
		}

		static InvalidDataException Bad( string message ) => new( message );
	}

	/// <summary>Reads the structure of a kn5 from a seekable stream: texture image bytes and
	/// vertex blocks are skipped by seeking, never read. The stream is left open, positioned
	/// after the top node's subtree; trailing bytes are ignored, as the game does.</summary>
	public static Kn5 Open( Stream stream )
	{
		var s = new Scanner( stream );
		var magic = s.Bytes( 6 );
		if ( magic[0] == 's' && magic[1] == 0x3f && magic[2] == '6' && magic[3] == '9' && magic[4] == '6' && magic[5] == '9' )
			throw new InvalidDataException( "is a CSP-encrypted kn5 (Custom Shaders Patch protection), which is not supported" );
		if ( !magic.SequenceEqual( Encoding.ASCII.GetBytes( "sc6969" ) ) )
			throw new InvalidDataException( "is not a kn5 file" );

		var version = s.U32();
		if ( version == 1 )
			throw new InvalidDataException( "is a version 1 kn5 (32-bit indices), which is not read" );

		uint dlcKey = 0;
		if ( version > 5 )
			dlcKey = s.U32(); // a DLC's key: read and kept, never refused (see plan step 3.4)

		var kn5 = new Kn5 { Version = version, DlcKey = dlcKey };

		for ( int i = 0, n = s.Count( "texture" ); i < n; i++ )
		{
			var active = s.I32();
			if ( active == 0 ) continue;
			var name = s.String();
			var size = s.U32();
			kn5.Textures.Add( new TextureEntry { Name = name, Active = active, Offset = s.Position, Size = size } );
			s.Skip( size );
		}

		for ( int i = 0, n = s.Count( "material" ); i < n; i++ )
		{
			var mat = new Kn5Material
			{
				Name = s.String(),
				Shader = s.String(),
				AlphaBlendMode = s.U8(),
				AlphaTested = s.U8() != 0,
				DepthMode = version > 4 ? s.I32() : 0,
			};
			for ( int p = 0, pc = s.Count( "shader property" ); p < pc; p++ )
			{
				var prop = new ShaderProperty { Name = s.String(), Value = s.F32() };
				for ( int k = 0; k < 2; k++ ) prop.Value2[k] = s.F32();
				for ( int k = 0; k < 3; k++ ) prop.Value3[k] = s.F32();
				for ( int k = 0; k < 4; k++ ) prop.Value4[k] = s.F32();
				mat.Properties.Add( prop );
			}
			for ( int t = 0, tc = s.Count( "texture slot" ); t < tc; t++ )
			{
				mat.Textures.Add( new TextureMapping { Name = s.String(), Slot = s.I32(), Texture = s.String() } );
			}
			kn5.Materials.Add( mat );
		}

		// (parent, children still to read); a loop, so a deep tree cannot overflow the stack
		var pending = new List<(int Parent, int Left)> { (-1, 1) };
		while ( pending.Count > 0 )
		{
			var top = pending[^1];
			pending.RemoveAt( pending.Count - 1 );
			var (parent, left) = top;
			if ( left == 0 ) continue;
			pending.Add( (parent, left - 1) );

			var classAt = s.Position;
			var classNumber = s.I32();
			var cls = classNumber switch
			{
				0 or 1 => NodeClass.Base,
				2 => NodeClass.Mesh,
				3 => NodeClass.SkinnedMesh,
				_ => throw new InvalidDataException( $"node class {classNumber} at byte {classAt}" ),
			};
			var name = s.String();
			var childCount = s.Count( "child" );
			var active = s.U8() != 0;
			var matrix = Identity();
			MeshInfo mesh = null;

			if ( cls == NodeClass.Base )
			{
				if ( classNumber == 1 ) matrix = s.Matrix();
			}
			else
			{
				var skinned = cls == NodeClass.SkinnedMesh;
				mesh = new MeshInfo
				{
					CastShadows = s.U8() != 0,
					IsVisible = s.U8() != 0,
					IsTransparent = s.U8() != 0,
				};
				if ( skinned )
				{
					for ( int b = 0, bc = s.Count( "bone" ); b < bc; b++ )
					{
						var boneName = s.String();
						mesh.Bones.Add( (boneName, s.Matrix()) );
					}
				}
				var stride = skinned ? SkinnedVertexStride : VertexStride;
				mesh.VertexStride = stride;
				mesh.VertexCount = s.U32();
				mesh.VertexOffset = s.Position;
				s.Skip( (long)mesh.VertexCount * stride );
				mesh.IndexCount = s.U32();
				mesh.IndexOffset = s.Position;
				s.Skip( (long)mesh.IndexCount * 2 );
				mesh.MaterialId = s.U32();
				// layer and LOD range came with version 3, the bounding sphere and the
				// "renderable" flag (plain meshes only) with version 4
				if ( version >= 3 )
				{
					mesh.Layer = s.U32();
					mesh.LodIn = s.F32();
					mesh.LodOut = s.F32();
				}
				if ( !skinned && version >= 4 )
				{
					mesh.BoundingCentre = new[] { s.F32(), s.F32(), s.F32() };
					mesh.BoundingRadius = s.F32();
					mesh.IsRenderable = s.U8() != 0;
				}
			}

			var index = kn5.Nodes.Count;
			kn5.Nodes.Add( new Node { Class = cls, Name = name, Active = active, Parent = parent, Matrix = matrix, Mesh = mesh } );
			if ( parent >= 0 ) kn5.Nodes[parent].Children.Add( index );
			pending.Add( (index, childCount) );
		}

		return kn5;
	}
}

/// <summary>Fetches the big blocks of one kn5: textures, vertices, indices, on demand.</summary>
public sealed class Kn5Reader
{
	readonly Stream stream;

	public Kn5Reader( Stream stream )
	{
		if ( !stream.CanSeek ) throw new InvalidDataException( "kn5 stream must be seekable" );
		this.stream = stream;
	}

	public byte[] RawBlock( long offset, int size )
	{
		if ( size < 0 || offset < 0 || offset + size > stream.Length )
			throw new InvalidDataException( $"a block of {size} bytes at byte {offset} runs past the end of the file" );
		var b = new byte[size];
		stream.Seek( offset, SeekOrigin.Begin );
		stream.ReadExactly( b, 0, size );
		return b;
	}

	/// <summary>The image file of a texture, as stored (usually DDS).</summary>
	public byte[] Texture( TextureEntry texture ) => RawBlock( texture.Offset, checked((int)texture.Size) );

	/// <summary>Every vertex record of a mesh. Plain records carry zero weights/bone indices.</summary>
	public Kn5Vertex[] Vertices( MeshInfo mesh )
	{
		var stride = (int)mesh.VertexStride;
		var block = RawBlock( mesh.VertexOffset, checked((int)mesh.VertexCount * stride) );
		var output = new Kn5Vertex[mesh.VertexCount];
		for ( int i = 0; i < output.Length; i++ )
		{
			var o = i * stride;
			float F( int at ) => BitConverter.ToSingle( block, o + at );
			var v = new Kn5Vertex();
			v.Position[0] = F( 0 ); v.Position[1] = F( 4 ); v.Position[2] = F( 8 );
			v.Normal[0] = F( 12 ); v.Normal[1] = F( 16 ); v.Normal[2] = F( 20 );
			v.Uv[0] = F( 24 ); v.Uv[1] = F( 28 );
			v.Tangent[0] = F( 32 ); v.Tangent[1] = F( 36 ); v.Tangent[2] = F( 40 );
			if ( stride >= 76 )
			{
				for ( int k = 0; k < 4; k++ ) v.Weights[k] = F( 44 + k * 4 );
				for ( int k = 0; k < 4; k++ ) v.BoneIndices[k] = F( 60 + k * 4 );
			}
			output[i] = v;
		}
		return output;
	}

	public ushort[] Indices( MeshInfo mesh )
	{
		var block = RawBlock( mesh.IndexOffset, checked((int)mesh.IndexCount * 2) );
		var output = new ushort[mesh.IndexCount];
		for ( int i = 0; i < output.Length; i++ )
			output[i] = BitConverter.ToUInt16( block, i * 2 );
		return output;
	}
}
