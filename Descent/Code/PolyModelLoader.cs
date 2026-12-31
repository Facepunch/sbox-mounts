using System;
using System.Buffers.Binary;
using System.Text;

namespace Descent;

/// <summary>
/// Converts one Descent polygon model (PIG polymodel + opcode stream) to a static s&amp;box model in its rest pose.
/// Opcode layouts: Descent-master 3D/INTERP.ASM (op_defpoints, op_defp_start, op_flatpoly, op_tmappoly,
/// op_sortnorm, op_rodbm, op_subcall, op_glow); all 78 retail models walk to their EOFs with these sizes.
/// Individual parts are posed by DescentRobot using the PIG joint table.
/// </summary>
internal sealed partial class PolyModelLoader( int index, int part = -1 ) : ResourceLoader<GameMount>
{
	/// <summary>
	/// Source units per Descent unit. Taken from the addon's ENT.DescentUnitScale = 10
	/// (npc_vj_descent_flyer_base/shared.lua); the addon's sandbox tuning takes precedence over the C source.
	/// </summary>
	internal const float UnitScale = 10f;

	internal struct Vertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector3 Tangent;
		[VertexLayout.TexCoord] public Vector4 Uv;
	}

	sealed class Batch
	{
		public readonly List<Vertex> Vertices = [];
		public readonly List<int> Indices = [];
	}

	/// <summary>Addon SMD (x,-z,y) followed by +90 degrees yaw, as in Descent_TransformSubmodel.</summary>
	internal static Vector3 ToSbox( Vector3 d ) => new( d.z, d.x, d.y );

	static Vector3 BoundsPoint( (float X, float Y, float Z) v ) => ToSbox( new Vector3( v.X, v.Y, v.Z ) ) * UnitScale;

	internal static BBox Bounds( PigFile.PolyModel model ) => new BBox( BoundsPoint( model.Mins ), BoundsPoint( model.Maxs ) );

	readonly Dictionary<int, Batch> _batches = [];
	Vector3[] _points;
	PigFile.PolyModel _model;
	ReadOnlyMemory<byte> _data;

	int U16( int at ) => BinaryPrimitives.ReadUInt16LittleEndian( _data.Span[at..] );
	float Fix( int at ) => BinaryPrimitives.ReadInt32LittleEndian( _data.Span[at..] ) / 65536f;
	Vector3 Vec( int at ) => new( Fix( at ), Fix( at + 4 ), Fix( at + 8 ) );

	protected override object Load()
	{
		try { return BuildModel(); }
		finally
		{
			_batches.Clear();
			_points = null;
			_data = default;
			_model = null;
		}
	}

	Model BuildModel()
	{
		var pig = Host.Pig;
		_model = pig.Models[index];
		_data = pig.ReadModel( _model );
		_remainingOps = _data.Length / 2;
		_points = new Vector3[1000];
		Walk( part < 0 ? 0 : _model.SubmodelPointers[part], Vector3.Zero );

		var builder = Model.Builder.WithName( Path );
		var bounds = Bounds( _model );
		if ( part >= 0 )
		{
			bool first = true;
			foreach ( var batch in _batches.Values )
				foreach ( var vertex in batch.Vertices )
				{
					bounds = first ? new BBox( vertex.Position, vertex.Position ) : bounds.AddPoint( vertex.Position );
					first = false;
				}
		}
		var morph = part >= 0 ? new List<MorphBatch>() : null;
		foreach ( var (material, batch) in _batches )
		{
			var mat = (part >= 0 || index == pig.Ship?.Model) && material >= 0 ? Host.RobotMaterial( material ) :
				Material.Load( material < 0 ? $"mount://descent/materials/flat{~material}.vmat" : Host.TexturePath( material, material: true ) );
			if ( mat is not { IsError: false } ) throw new InvalidDataException( $"Missing material {material} for {Path}" );
			var mesh = new Mesh( mat );
			var vertices = batch.Vertices.ToArray();
			var indices = batch.Indices.ToArray();
			morph?.Add( Paths( mat, vertices, indices, bounds, part == 0 ) );
			mesh.CreateVertexBuffer( vertices.Length, vertices );
			mesh.CreateIndexBuffer( indices.Length, indices );
			mesh.Bounds = bounds;
			builder.AddMesh( mesh );
		}
		builder.AddBone( "root", Vector3.Zero, Rotation.Identity, bounds );
		var result = builder.Create();
		if ( morph is { Count: > 0 } )
			Host.MorphParts[(index, part)] = new( bounds, morph.ToArray(), morph.Max( batch => batch.Seconds.Max() ) );
		return result;
	}


	int _remainingOps;
	void Walk( int o, Vector3 origin, int depth = 0 )
	{
		bool glow = false;
		while ( true )
		{
			if ( depth > 256 || --_remainingOps < 0 || o < 0 || o > _data.Length - 2 )
				throw new InvalidDataException( $"Invalid model traversal in {Path}" );
			int op = U16( o );
			switch ( op )
			{
				case 0: return;
				case 1: // defpoints
					{
						int n = U16( o + 2 );
						for ( int i = 0; i < n; i++ ) _points[i] = Vec( o + 4 + i * 12 ) + origin;
						o += 4 + n * 12;
						break;
					}
				case 7: // defpoints with start
					{
						int n = U16( o + 2 ), start = U16( o + 4 );
						for ( int i = 0; i < n; i++ ) _points[start + i] = Vec( o + 8 + i * 12 ) + origin;
						o += 8 + n * 12;
						break;
					}
				case 2: // flat polygon
					{
						int n = U16( o + 2 );
						AddFace( o, n, ~U16( o + 28 ), uvs: -1 );
						o += 30 + ((n & ~1) + 1) * 2;
						break;
					}
				case 3: // texture-mapped polygon
					{
						int n = U16( o + 2 );
						int list = o + 30, uvs = list + ((n & ~1) + 1) * 2;
						AddFace( o, n, Host.ModelTexture( _model, U16( o + 28 ) ), uvs, glow );
						glow = false;
						o = uvs + n * 12;
						break;
					}
				case 4: // sort by normal: both halves are real geometry for a static model
					{
						int front = U16( o + 28 ), back = U16( o + 30 );
						Walk( o + back, origin, depth + 1 );
						Walk( o + front, origin, depth + 1 );
						o += 32;
						break;
					}
				case 5: o += 36; break; // rod bitmap (not used by robots)
				case 6: // call a subobject at its offset
					if ( part < 0 ) Walk( o + U16( o + 16 ), origin + Vec( o + 4 ), depth + 1 );
					o += 20;
					break;
				case 8: glow = U16( o + 2 ) == 0; o += 4; break;  // glow value for next poly
				default: throw new InvalidDataException( $"Invalid polymodel opcode {op} in {Path}" );
			}
		}
	}

	void AddFace( int o, int count, int material, int uvs, bool glow = false )
	{
		if ( !_batches.TryGetValue( material, out var batch ) ) _batches.Add( material, batch = new Batch() );
		var normal = ToSbox( Vec( o + 16 ) ).Normal;
		int first = batch.Vertices.Count;
		for ( int i = 0; i < count; i++ )
		{
			var position = ToSbox( _points[U16( o + 30 + i * 2 )] ) * UnitScale;
			var uv = uvs < 0 ? Vector2.Zero : new Vector2( Fix( uvs + i * 12 ), Fix( uvs + i * 12 + 4 ) );
			batch.Vertices.Add( new Vertex { Position = position, Normal = normal, Uv = new Vector4( uv.x, uv.y, glow ? 1 : 0, 0 ) } );
		}

		// Match the cross product to the outward PIG face normal.
		for ( int i = 1; i < count - 1; i++ )
		{
			var a = batch.Vertices[first].Position;
			var b = batch.Vertices[first + i].Position;
			var c = batch.Vertices[first + i + 1].Position;
			bool flip = Vector3.Dot( Vector3.Cross( b - a, c - a ), normal ) < 0;
			batch.Indices.Add( first );
			batch.Indices.Add( first + (flip ? i + 1 : i) );
			batch.Indices.Add( first + (flip ? i : i + 1) );
		}
		for ( int i = first; i < batch.Vertices.Count; i++ )
		{
			var v = batch.Vertices[i];
			v.Tangent = Vector3.Cross( normal, Vector3.Up ).Normal is { IsNearZeroLength: false } t ? t : Vector3.Forward;
			batch.Vertices[i] = v;
		}
	}
}
