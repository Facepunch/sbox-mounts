using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;

namespace ShadowsOfTheEmpire;

// One bank per mount. Scene and menu instances both resolve the same loader.
internal sealed class JetBank : ResourceLoader<GameMount>
{
	const string Item = "entities/sents/sote_jetpack";
	const string Url = "mount://sote/" + Item + ".prefab";
	readonly List<Resource> resources = new();
	PrefabFile prefab;
	internal Model Pack, Pickup;
	internal Model[] Exhaust;
	internal Rotation[] Flight;
	internal SoundEvent Motor, Chime;
	internal JetHud Hud;
	internal bool Retired => IsShutdown;

	internal static void Register( MountContext context ) =>
		context.Add( ResourceType.PrefabFile, Item, new JetBank { Tags = { "item" } } );

	internal static JetBank Current()
	{
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( Url ) is not JetBank bank || bank.IsShutdown ) return null;
		if ( bank.Pack == null && PrefabFile.Load( Url ) == null ) return null;
		return bank.Pack == null ? null : bank;
	}

	static SoundEvent Audio( string name )
	{
		var file = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
		return file == null || !file.IsValid ? null : new SoundEvent { Sounds = [file], UI = name == "beeps" };
	}

	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		using var data = Host.OpenData( "DATA14.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/jetpack", staged );
		var (pickup,pack) = level.JetModels( meshes );
		var frames = level.BuildImpacts( meshes, "sote/jetpack" );
		var flight = level.FlightPose();
		var hud = new JetHud( exe );
		var motor = Audio( "falcfly" );
		var chime = Audio( "beeps" );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "SOTE Jetpack" );
		using ( builder.Scope() )
		{
			var obj = new GameObject( true, "SOTE Jetpack" );
			var display = new GameObject( obj, true, "Jetpack display" );
			display.AddComponent<ModelRenderer>().Model = pickup;
			PickupSpin.Attach( display, 0 );
			var trigger = obj.AddComponent<BoxCollider>();
			trigger.Center = pickup.Bounds.Center;
			trigger.Scale = pickup.Bounds.Size;
			trigger.IsTrigger = true;
			obj.AddComponent<JetPickup>().ConsumeOnPickup = true;
			var camera = new GameObject( obj, true, "Thumbnail" );
			camera.LocalRotation = Rotation.From( 18, 35, 0 );
			camera.AddComponent<ThumbnailCamera>().FitToBounds = true;
		}
		var item = builder.Create();
		if ( item == null ) return null;
		resources.AddRange( staged );
		Pickup = pickup;
		Exhaust = frames;
		Flight = flight;
		Hud = hud;
		Motor = motor;
		Chime = chime;
		Pack = pack;
		return prefab = item;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		Pack = Pickup = null;
		Hud = null;
		Exhaust = null;
		Flight = null;
		Motor = Chime = null;
		resources.Clear();
		base.Shutdown();
	}
}

internal sealed partial class LevelData
{
	int JetObject()
	{
		var objects = ReadGroups().Find( g => g.Type == Dfob );
		Require( objects.Stride == 164 && objects.Count == 112 );
		int p = objectOrigin + objects.Offset + 19 * objects.Stride;
		Require( Big( p + 132 ) == 5 && Big( p + 100 ) == 0x10001 && Big( p + 152 ) == 0 &&
			Position( p + 76, true ) == Position( p + 104, true ) && Big( p + 136 ) == 0 );
		return p;
	}

	internal void JetStation( GameObject world, int level )
	{
		if ( level == 15 )
		{
			world.AddComponent<JetPickup>().IssueOnEntry = true;
			return;
		}
		int p = JetObject();
		var obj = new GameObject( world, true, "Gall jetpack" );
		obj.LocalPosition = Position( p + 76, true ) * PcMeshes.Scale;
		obj.AddComponent<ModelRenderer>();
		PickupSpin.Attach( obj, Position( p + 116, true ).x );
		obj.AddComponent<JetPickup>();
	}

	internal (Model,Model) JetModels( PcMeshes meshes )
	{
		int obj = JetObject();
		int node = ReadRoot( Big( obj + 128 ), default ).Node;
		int selector = Pointer( Pointer( node + 16 ) );
		Require( NodeInfo( selector ) == (28,4) );
		var pickup = meshes.BuildModel( "sote/jetpack/item", DetailParts( selector ) );

		var human = ReadGroups().Find( g => g.Type == 0x48756d6e );
		Require( human.Count == 1 && human.Stride == 612 );
		int p = objectOrigin + human.Offset;
		// Humn +604 is the mesh list gated by ownership at 44D584.
		int id = Big( p + 604 );
		Require( id >> 24 == 5 );
		int list = Pointer( header + 36 ) + 24 * (id & 0xffffff);
		Require( NodeInfo( list ) == (36,5) );
		var root = ReadRoot( Big( p + 584 ), default );
		var pose = ReadPose( new Troop( 0, human.Offset, -1, default, root, ReadRoot( Big( p + 388 ), default ).Node ) );
		var parts = new Part[5];
		for ( int i = 0; i < parts.Length; i++ )
		{
			int record = Pointer( Pointer( list + 16 ) + i * 4 );
			int index = (record - geometry) / 44;
			Require( Record( index ) == record );
			var part = pose.Parts.Find( item => item.Record == index );
			float scale = part.Matrix.X.Length;
			Require( scale > 0 );
			// PC pack axes are lateral, rearward and up in the chest frame.
			parts[i] = new Part( index, new Basis( Vector3.Left * scale, Vector3.Backward * scale,
				Vector3.Up * scale, default ) );
		}
		return (pickup, meshes.BuildModel( "sote/jetpack/back", parts ));
	}
}
