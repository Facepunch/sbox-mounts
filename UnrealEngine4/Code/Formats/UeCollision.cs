using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace UnrealEngine4.Formats;

public struct UeCollisionSphere
{
	public UeVector3 Center;
	public float Radius;
}

public struct UeCollisionBox
{
	public UeVector3 Center;
	public UeRotator Rotation;
	public float X, Y, Z;
}

public struct UeCollisionSphyl
{
	public UeVector3 Center;
	public UeRotator Rotation;
	public float Radius;
	public float Length;
}

public struct UeCollisionConvex
{
	public UeVector3[] Vertices;
}

public sealed class UeCollisionShapeData
{
	public List<UeCollisionSphere> Spheres = [];
	public List<UeCollisionBox> Boxes = [];
	public List<UeCollisionSphyl> Sphyls = [];
	public List<UeCollisionConvex> Convexes = [];
	/// <summary>The body blocks players with its render triangles instead of the authored shapes.</summary>
	public bool ComplexAsSimple;
	public bool HasShapes => Spheres.Count + Boxes.Count + Sphyls.Count + Convexes.Count > 0;
}

public static class UeCollision
{
	public static UeCollisionShapeData Parse( Ue4Package package )
	{
		var body = package.FindExportByClass( "BodySetup" )
			?? package.Exports.FirstOrDefault( e => e.ClassName.Equals( "BodySetup", StringComparison.OrdinalIgnoreCase ) );
		if ( body == null ) return new UeCollisionShapeData();

		var props = package.GetProperties( body );
		var result = ParseAggGeom( props.Find( "AggGeom" )?.Struct );
		result.ComplexAsSimple = props.Find( "CollisionTraceFlag" )?.StringValue?.EndsWith( "CTF_UseComplexAsSimple", StringComparison.OrdinalIgnoreCase ) == true;
		return result;
	}

	public static UeCollisionShapeData ParseAggGeom( UeStruct? agg )
	{
		var result = new UeCollisionShapeData();
		if ( agg == null ) return result;
		if ( agg.Find( "SphereElems" ) is { Kind: UePropertyKind.Array, Elements: not null } spheres )
		{
			foreach ( var element in spheres.Elements )
			{
				if ( element.Struct == null ) continue;
				var radius = element.Struct.Find( "Radius" )?.FloatValue ?? 0f;
				if ( radius <= 0f ) continue;
				result.Spheres.Add( new UeCollisionSphere
				{
					Center = ReadVector( element.Struct.Find( "Center" ) ),
					Radius = radius
				} );
			}
		}

		if ( agg.Find( "BoxElems" ) is { Kind: UePropertyKind.Array, Elements: not null } boxes )
		{
			foreach ( var element in boxes.Elements )
			{
				if ( element.Struct == null ) continue;
				var x = element.Struct.Find( "X" )?.FloatValue ?? 0f;
				var y = element.Struct.Find( "Y" )?.FloatValue ?? 0f;
				var z = element.Struct.Find( "Z" )?.FloatValue ?? 0f;
				if ( x <= 0f || y <= 0f || z <= 0f ) continue;
				result.Boxes.Add( new UeCollisionBox
				{
					Center = ReadVector( element.Struct.Find( "Center" ) ),
					Rotation = ReadRotator( element.Struct.Find( "Rotation" ) ),
					X = x,
					Y = y,
					Z = z
				} );
			}
		}

		if ( agg.Find( "SphylElems" ) is { Kind: UePropertyKind.Array, Elements: not null } sphyls )
		{
			foreach ( var element in sphyls.Elements )
			{
				if ( element.Struct == null ) continue;
				var radius = element.Struct.Find( "Radius" )?.FloatValue ?? 0f;
				var length = element.Struct.Find( "Length" )?.FloatValue ?? 0f;
				if ( radius <= 0f ) continue;
				result.Sphyls.Add( new UeCollisionSphyl
				{
					Center = ReadVector( element.Struct.Find( "Center" ) ),
					Rotation = ReadRotator( element.Struct.Find( "Rotation" ) ),
					Radius = radius,
					Length = length
				} );
			}
		}

		if ( agg.Find( "ConvexElems" ) is { Kind: UePropertyKind.Array, Elements: not null } convexes )
		{
			foreach ( var element in convexes.Elements )
			{
				if ( element.Struct == null ) continue;
				var vertices = ReadVertexData( element.Struct.Find( "VertexData" ) );
				if ( vertices.Length == 0 ) continue;
				ApplyConvexTransform( element.Struct.Find( "Transform" ), vertices );
				result.Convexes.Add( new UeCollisionConvex { Vertices = vertices } );
			}
		}

		return result;
	}

	static UeVector3[] ReadVertexData( UeProperty? vertexData )
	{
		if ( vertexData == null ) return [];
		if ( vertexData.Elements is { Count: > 0 } elements )
		{
			var result = new List<UeVector3>( elements.Count );
			foreach ( var element in elements )
			{
				if ( element.Raw is { Length: >= 12 } raw )
					result.Add( ReadVector( raw, 0 ) );
			}
			return result.ToArray();
		}

		// Older parser fallback: raw block is count + inline array header + packed FVectors.
		if ( vertexData.Raw is { Length: >= 56 } bytes )
		{
			var count = BinaryPrimitives.ReadInt32LittleEndian( bytes );
			if ( count <= 0 || count > 1_000_000 ) return [];
			var headerSize = bytes.Length - count * 12;
			if ( headerSize < 4 || headerSize > 128 ) return [];
			var result = new UeVector3[count];
			for ( var i = 0; i < count; i++ )
				result[i] = ReadVector( bytes, headerSize + i * 12 );
			return result;
		}
		return [];
	}

	static void ApplyConvexTransform( UeProperty? transformProp, UeVector3[] vertices )
	{
		var transform = transformProp?.Struct;
		if ( transform == null ) return;
		var translation = ReadVector( transform.Find( "Translation" ) );
		var scale = ReadVector( transform.Find( "Scale3D" ), new UeVector3( 1, 1, 1 ) );
		var rotationProp = transform.Find( "Rotation" );
		var hasRotation = rotationProp?.Raw is { Length: >= 16 };
		var q = new UeVector4( 0, 0, 0, 1 );
		if ( hasRotation )
		{
			var raw = rotationProp!.Raw!;
			q = new UeVector4(
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 0 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 4 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 8 ) ),
				BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 12 ) ) );
		}
		var identity = !hasRotation || ( MathF.Abs( q.X ) < 1e-6f && MathF.Abs( q.Y ) < 1e-6f && MathF.Abs( q.Z ) < 1e-6f && MathF.Abs( MathF.Abs( q.W ) - 1f ) < 1e-6f );
		var identityScale = MathF.Abs( scale.X - 1f ) < 1e-6f && MathF.Abs( scale.Y - 1f ) < 1e-6f && MathF.Abs( scale.Z - 1f ) < 1e-6f;
		if ( identity && identityScale && translation.X == 0f && translation.Y == 0f && translation.Z == 0f ) return;

		for ( var i = 0; i < vertices.Length; i++ )
		{
			var v = new UeVector3( vertices[i].X * scale.X, vertices[i].Y * scale.Y, vertices[i].Z * scale.Z );
			if ( !identity ) v = Rotate( q, v );
			vertices[i] = v + translation;
		}
	}

	static UeVector3 Rotate( UeVector4 q, UeVector3 v )
	{
		var length = MathF.Sqrt( q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W );
		if ( length < 1e-8f ) return v;
		var x = q.X / length; var y = q.Y / length; var z = q.Z / length; var w = q.W / length;
		var tx = 2f * ( y * v.Z - z * v.Y );
		var ty = 2f * ( z * v.X - x * v.Z );
		var tz = 2f * ( x * v.Y - y * v.X );
		return new UeVector3(
			v.X + w * tx + ( y * tz - z * ty ),
			v.Y + w * ty + ( z * tx - x * tz ),
			v.Z + w * tz + ( x * ty - y * tx ) );
	}

	static UeVector3 ReadVector( UeProperty? prop, UeVector3 fallback = default )
	{
		if ( prop?.Raw is { Length: >= 12 } raw ) return ReadVector( raw, 0 );
		return fallback;
	}

	static UeVector3 ReadVector( byte[] raw, int offset ) => new(
		BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( offset ) ),
		BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( offset + 4 ) ),
		BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( offset + 8 ) ) );

	static UeRotator ReadRotator( UeProperty? prop )
	{
		if ( prop?.Raw is not { Length: >= 12 } raw ) return default;
		return new UeRotator(
			BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 0 ) ),
			BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 4 ) ),
			BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( 8 ) ) );
	}
}
