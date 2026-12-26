using System;
using System.Collections.Generic;
using System.IO;

namespace UnrealEngine4.Formats;

public struct UeQuaternion
{
	public float X, Y, Z, W;
	public UeQuaternion( float x, float y, float z, float w ) { X = x; Y = y; Z = z; W = w; }
	public static UeQuaternion Identity => new( 0, 0, 0, 1 );
}

public struct UeTransform
{
	public UeQuaternion Rotation;
	public UeVector3 Translation;
	public UeVector3 Scale;
}

public sealed class UeBone
{
	public string Name = string.Empty;
	public int Parent = -1;
	public UeTransform BindPose;
}

public sealed class UeSkeletonData
{
	public List<UeBone> Bones = [];
	public Dictionary<string, int> NameToIndex = new( StringComparer.OrdinalIgnoreCase );
}

public static class UeSkeleton
{
	public static UeSkeletonData Parse( Ue4Package package )
	{
		var export = package.FindExportByClass( "Skeleton" );
		if ( export == null )
		{
			foreach ( var candidate in package.Exports )
				if ( candidate.ClassName.Contains( "Skeleton", StringComparison.OrdinalIgnoreCase ) && !candidate.ClassName.Contains( "Mesh", StringComparison.OrdinalIgnoreCase ) )
				{
					export = candidate;
					break;
				}
		}
		if ( export == null ) throw new InvalidDataException( $"No Skeleton export in {package.PackagePath}" );
		package.GetProperties( export );
		var data = package.ReadExportData( export ) ?? throw new InvalidDataException( $"Missing export data in {package.PackagePath}" );
		var reader = new UeReader( data, package.Names, package.PackagePath, export.TagEnd );
		reader.SkipObjectGuid();
		var skeleton = new UeSkeletonData();
		ReadReferenceSkeleton( ref reader, skeleton );
		return skeleton;
	}

	public static void ReadReferenceSkeleton( ref UeReader reader, UeSkeletonData target )
	{
		var boneCount = reader.ReadCount( "reference bone count", 1_000_000 );
		var infos = new (string Name, int Parent)[boneCount];
		for ( var i = 0; i < boneCount; i++ )
		{
			var name = reader.ReadFName( "bone name" );
			var parent = reader.ReadInt( "bone parent index" );
			infos[i] = ( name, parent );
		}

		var poseCount = reader.ReadCount( "reference bone pose count", 1_000_000 );
		var poses = new UeTransform[poseCount];
		for ( var i = 0; i < poseCount; i++ )
			poses[i] = reader.ReadTransform( "reference bone pose" );

		// RawNameToIndexMap (cooked FName + int32 pairs); not required, so skip if well-formed.
		var mapCount = reader.ReadCount( "bone name map count", 1_000_000 );
		reader.Skip( checked( mapCount * 12 ), "bone name map" );

		if ( boneCount != poseCount )
			throw new InvalidDataException( $"Mismatched bone info/pose counts {boneCount}/{poseCount} in {reader.Remaining}" );

		for ( var i = 0; i < boneCount; i++ )
		{
			var bone = new UeBone { Name = infos[i].Name, Parent = infos[i].Parent, BindPose = poses[i] };
			target.Bones.Add( bone );
			target.NameToIndex.TryAdd( bone.Name, i );
		}
	}
}
