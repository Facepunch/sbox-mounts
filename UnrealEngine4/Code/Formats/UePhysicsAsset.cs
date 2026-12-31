using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace UnrealEngine4.Formats;

public enum UeConstraintMotion
{
	Free,
	Limited,
	Locked
}

public sealed class UePhysicsBody
{
	public string BoneName = string.Empty;
	public UeCollisionShapeData Shapes = new();
}

public sealed class UePhysicsConstraint
{
	public string JointName = string.Empty;
	public string Bone1 = string.Empty;
	public string Bone2 = string.Empty;
	public UeVector3 Pos1;
	public UeVector3 PriAxis1 = new( 1, 0, 0 );
	public UeVector3 SecAxis1 = new( 0, 1, 0 );
	public UeVector3 Pos2;
	public UeVector3 PriAxis2 = new( 1, 0, 0 );
	public UeVector3 SecAxis2 = new( 0, 1, 0 );
	public UeConstraintMotion Swing1Motion = UeConstraintMotion.Free;
	public UeConstraintMotion Swing2Motion = UeConstraintMotion.Free;
	public float Swing1LimitDegrees = 45f;
	public float Swing2LimitDegrees = 45f;
	public UeConstraintMotion TwistMotion = UeConstraintMotion.Free;
	public float TwistLimitDegrees = 45f;
	public bool DisableCollision;
}

public sealed class UePhysicsAssetData
{
	public List<UePhysicsBody> Bodies = [];
	public List<UePhysicsConstraint> Constraints = [];
}

public static class UePhysicsAsset
{
	public static UePhysicsAssetData Parse( Ue4Package package )
	{
		var result = new UePhysicsAssetData();
		var asset = package.FindExportByClass( "PhysicsAsset" );
		if ( asset == null )
		{
			foreach ( var candidate in package.Exports )
			{
				if ( candidate.ClassName.Contains( "PhysicsAsset", StringComparison.OrdinalIgnoreCase ) )
				{
					asset = candidate;
					break;
				}
			}
		}
		if ( asset == null ) return result;

		var props = package.GetProperties( asset );
		if ( props.Find( "SkeletalBodySetups" ) is { Elements: not null } bodySetups )
		{
			foreach ( var element in bodySetups.Elements )
			{
				var export = ResolveExport( package, element );
				if ( export == null ) continue;
				var bodyProps = package.GetProperties( export );
				var boneName = bodyProps.GetName( "BoneName" );
				if ( string.IsNullOrWhiteSpace( boneName ) ) continue;
				result.Bodies.Add( new UePhysicsBody
				{
					BoneName = boneName,
					Shapes = UeCollision.ParseAggGeom( bodyProps.Find( "AggGeom" )?.Struct )
				} );
			}
		}

		if ( props.Find( "ConstraintSetup" ) is { Elements: not null } constraintSetups )
		{
			foreach ( var element in constraintSetups.Elements )
			{
				var export = ResolveExport( package, element );
				if ( export == null ) continue;
				var templateProps = package.GetProperties( export );
				var instance = templateProps.Find( "DefaultInstance" )?.Struct;
				if ( instance == null ) continue;

				var constraint = new UePhysicsConstraint
				{
					JointName = instance.GetName( "JointName" ),
					Bone1 = instance.GetName( "ConstraintBone1" ),
					Bone2 = instance.GetName( "ConstraintBone2" ),
					Pos1 = ReadVector( instance.Find( "Pos1" ), default ),
					PriAxis1 = ReadVector( instance.Find( "PriAxis1" ), new UeVector3( 1, 0, 0 ) ).Normalize(),
					SecAxis1 = ReadVector( instance.Find( "SecAxis1" ), new UeVector3( 0, 1, 0 ) ).Normalize(),
					Pos2 = ReadVector( instance.Find( "Pos2" ), default ),
					PriAxis2 = ReadVector( instance.Find( "PriAxis2" ), new UeVector3( 1, 0, 0 ) ).Normalize(),
					SecAxis2 = ReadVector( instance.Find( "SecAxis2" ), new UeVector3( 0, 1, 0 ) ).Normalize()
				};
				if ( string.IsNullOrWhiteSpace( constraint.Bone1 ) || string.IsNullOrWhiteSpace( constraint.Bone2 ) )
					continue;

				var profile = instance.Find( "ProfileInstance" )?.Struct;
				constraint.DisableCollision = profile?.GetBool( "bDisableCollision" ) ?? false;
				var cone = profile?.Find( "ConeLimit" )?.Struct;
				constraint.Swing1Motion = ReadMotion( cone, "Swing1Motion" );
				constraint.Swing2Motion = ReadMotion( cone, "Swing2Motion" );
				constraint.Swing1LimitDegrees = cone?.GetFloat( "Swing1LimitDegrees", 45f ) ?? 45f;
				constraint.Swing2LimitDegrees = cone?.GetFloat( "Swing2LimitDegrees", 45f ) ?? 45f;
				var twist = profile?.Find( "TwistLimit" )?.Struct;
				constraint.TwistMotion = ReadMotion( twist, "TwistMotion" );
				constraint.TwistLimitDegrees = twist?.GetFloat( "TwistLimitDegrees", 45f ) ?? 45f;
				result.Constraints.Add( constraint );
			}
		}

		return result;
	}

	static UeExport? ResolveExport( Ue4Package package, UeProperty element )
	{
		var reference = element.ObjectRef;
		if ( reference <= 0 || reference > package.Exports.Count ) return null;
		return package.Exports[reference - 1];
	}

	static UeConstraintMotion ReadMotion( UeStruct? owner, string name )
	{
		var property = owner?.Find( name );
		if ( property == null ) return UeConstraintMotion.Free;
		if ( property.Kind == UePropertyKind.Name )
		{
			var value = property.StringValue;
			if ( value.Contains( "Locked", StringComparison.OrdinalIgnoreCase ) ) return UeConstraintMotion.Locked;
			if ( value.Contains( "Limited", StringComparison.OrdinalIgnoreCase ) ) return UeConstraintMotion.Limited;
			return UeConstraintMotion.Free;
		}
		if ( property.Kind == UePropertyKind.Byte )
			return property.ByteValue switch { 1 => UeConstraintMotion.Limited, 2 => UeConstraintMotion.Locked, _ => UeConstraintMotion.Free };
		return UeConstraintMotion.Free;
	}

	static UeVector3 ReadVector( UeProperty? property, UeVector3 fallback )
	{
		if ( property?.Raw is { Length: >= 12 } raw ) return ReadVector( raw, 0 );
		return fallback;
	}

	static UeVector3 ReadVector( byte[] raw, int offset ) => new(
		BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( offset ) ),
		BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( offset + 4 ) ),
		BinaryPrimitives.ReadSingleLittleEndian( raw.AsSpan( offset + 8 ) ) );
}
