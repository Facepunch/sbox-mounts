using System;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class StaticMeshLoader( string package ) : ResourceLoader<TowerUniteMount>
{
	readonly string _package = package;

	protected override object Load()
	{
		var parsed = Host.ReadPackage( _package ) ?? throw new InvalidDataException( $"Missing mesh package {_package}" );
		var geometry = UeStaticMesh.Parse( parsed );
		return StaticMeshBuilder.Build( Host, _package, [], Path, geometry );
	}
}

sealed class SolidMaterialLoader : ResourceLoader<TowerUniteMount>
{
	protected override object Load()
	{
		var material = Material.Create( Path, "shaders/towerunite/pbr.shader" );
		if ( material == null ) return null;
		material.Set( "g_vColorTint", new Vector3( 0.5f, 0.5f, 0.5f ) );
		material.Set( "g_flRoughness", 0.65f );
		material.Set( "g_flMetalness", 0f );
		return material;
	}
}
