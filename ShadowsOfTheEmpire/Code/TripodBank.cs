using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed record Tripod( Model Frame, Model Barrel, Model Preview, float Height, float Range, float Delay, int Hp );

	internal Tripod ReadTripod( PcMeshes meshes, string name, int slot = 0 )
	{
		var groups = ReadGroups();
		var group = groups.Single( g => g.Type == 0x47756e21 );
		Require( (uint)slot < group.Count && group.Stride == 292 );
		int p = objectOrigin + group.Offset + slot * group.Stride;
		bool retracting = Big( p + 112 ) == 0x42d;
		float Value( int n ) => BitConverter.Int32BitsToSingle( Big( p+n ) );
		Require( (retracting || Big( p + 112 ) == 0x409) && Big( p+120 ) == 3 && Big( p+124 ) == 100 );
		Require( Value(92) == (retracting ? 2.5f : 3) && Value(96) == Value(92) &&
			Value(100) == (retracting ? -3 : -1) && Value(104) == 5 );
		Require( Value(156)>0 && Value(160)==100 && Value(164)==100 && Value(128)>=0 );
		int obj = Big( p + 108 );
		Require( Resolve( groups, obj ).Type == Dfob && Big( Payload( obj, 160 ) + 128 ) == Big( p+280 ) );
		int Child( int parent, int i )
		{
			Require( i < NodeInfo( parent ).Count );
			return Pointer( Pointer( parent+16 )+4*i );
		}
		var frame = ReadRoot( Big( p+280 ), default );
		var barrel = ReadRoot( Big( p+284 ), default );
		Require( Child( frame.Node,1 ) == barrel.Node && barrel.Translation == Vector3.Zero );
		List<Part> Read( int root, int index )
		{
			int selector = Child( root,0 );
			int reference = Big( p + 272 + index*4 );
			Require( reference >> 24 == 4 && selector == Pointer( header+32 ) + 24*(reference&0xffffff) );
			Require( NodeInfo( selector ) == (32,2-index) );
			int scale = Child( selector,0 );
			Require( NodeInfo( scale ) == (24,1) );
			var parts = DetailParts( scale );
			Require( parts.Count == (retracting ? (index == 0 ? 3 : 6) : (index == 0 ? 2 : 5)) );
			return parts;
		}
		var legs = Read( frame.Node,0 );
		var gun = Read( barrel.Node,1 );
		return new( meshes.BuildModel( name+"/frame", legs ), meshes.BuildModel( name+"/barrel", gun ),
			meshes.BuildModel( name+"/preview", legs.Concat(gun) ), Value(156)*PcMeshes.Scale,
			Value(160)*PcMeshes.Scale, Value(128), Big(p+124) );
	}
}

internal sealed class TripodBank : ResourceLoader<GameMount>
{
	const string Asset = "entities/npcs/echo_tripod";
	internal static void Register( MountContext context ) =>
		context.Add( ResourceType.PrefabFile, Asset, new TripodBank { Tags = { "npc" } } );

	internal static TripodBank Current()
	{
		const string path = "mount://sote/" + Asset + ".prefab";
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( path ) is not TripodBank entry || entry.IsShutdown ) return null;
		if ( entry.Rig == null ) PrefabFile.Load( path );
		return entry.Rig == null ? null : entry;
	}

	PrefabFile prefab;
	readonly List<Resource> resources = new();
	internal LevelData.Tripod Rig;
	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		using var data = Host.OpenData( "DATA04.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		const string name = "sote/npcs/tripod";
		var rig = level.ReadTripod( new PcMeshes( level, new PcPictures( exe ), name, staged ), name );
		var builder = new PrefabBuilder().WithName( Asset ).WithMetadata( "Title", "Echo Base Tripod Cannon" );
		using ( builder.Scope() )
		{
			var obj = new GameObject( true, "Echo Base Tripod Cannon" );
			obj.Tags.Add( "npc" );
			obj.Tags.Add( "imperial" );
			obj.AddComponent<ModelRenderer>().Model = rig.Preview;
			MenuPortrait.Frame( obj, -90 );
			obj.AddComponent<EchoTripod>();
		}
		prefab = builder.Create();
		resources.AddRange( staged );
		Rig = rig;
		return prefab;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		Rig = null;
		resources.Clear();
		base.Shutdown();
	}
}
