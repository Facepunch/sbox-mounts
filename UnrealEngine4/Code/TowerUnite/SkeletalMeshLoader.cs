using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class SkeletalMeshLoader( string package ) : ResourceLoader<TowerUniteMount>
{
	readonly string _package = package;

	protected override object Load()
	{
		var parsed = Host.ReadPackage( _package ) ?? throw new InvalidDataException( $"Missing skeletal mesh package {_package}" );
		var mesh = UeSkeletalMesh.Parse( parsed );
		return SkeletalMeshBuilder.Build( Host, _package, Path, mesh );
	}
}
