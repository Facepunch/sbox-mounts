using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// Each loader keeps one immutable prefab and its mesh resources for this mount.
internal sealed class PickupBank( int data, int index, int kind, int amount, string title ) : ResourceLoader<GameMount>
{
	readonly List<Resource> resources = new();
	PrefabFile prefab;

	internal static void Register( MountContext context, BaseFileSystem files )
	{
		void Add( MountContext context, string id, string title, int data, int index, int kind, int amount = 0 )
		{
			if ( files.FileExists( $"Sdata/DATA{data:D2}.DLL" ) )
				context.Add( ResourceType.PrefabFile, $"entities/sents/sote_pickup_{id}",
					new PickupBank( data, index, kind, amount, "SOTE " + title ) { Tags = { "item" } } );
		}
		Add( context, "health_small", "Small Health", 4, 5, 2, 10 );
		Add( context, "health_large", "Large Health", 4, 0, 2, 20 );
		Add( context, "health_full", "Full Health", 4, 17, 2, 100000 );
		Add( context, "invincibility", "Invincibility", 20, 13, 3, 30 );
		Add( context, "life", "Extra Life", 5, 94, 4, 1 );
		Add( context, "challenge", "Challenge Point", 4, 67, 21, 1 );
		Add( context, "pulse", "Pulse Cannon Ammo", 14, 49, 13 );
		Add( context, "flame", "Flamethrower Ammo", 10, 13, 14 );
		Add( context, "seekers", "Seekers Ammo", 4, 50, 15 );
		Add( context, "stunner", "Stunner Ammo", 26, 53, 16 );
		Add( context, "disruptor", "Disruptor Ammo", 25, 16, 17 );
	}

	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		using var file = Host.OpenData( $"DATA{data:D2}.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( file );
		var staged = new List<Resource>();
		string name = $"sote/items/{data}_{index}";
		var meshes = new PcMeshes( level, new PcPictures( exe ), name, staged );
		var (shared, yaw) = level.MenuItem( index, kind, amount );
		var model = meshes.BuildModel( name, level.DetailParts( shared ) );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title );
		using ( builder.Scope() )
		{
			var obj = new GameObject( true, title );
			var trigger = obj.AddComponent<BoxCollider>();
			trigger.Center = model.Bounds.Center;
			trigger.Scale = model.Bounds.Size;
			trigger.IsTrigger = true;
			var display = new GameObject( obj, true, "Pickup" );
			display.AddComponent<ModelRenderer>().Model = model;
			var item = PickupSpin.Attach( display, yaw );
			item.Kind = kind;
			item.Amount = amount;
			obj.AddComponent<PickupSet>();
			var camera = new GameObject( obj, true, "Thumbnail" );
			camera.LocalRotation = Rotation.From( 18, 35, 0 );
			camera.AddComponent<ThumbnailCamera>().FitToBounds = true;
		}
		var result = builder.Create();
		if ( result == null ) return null;
		resources.AddRange( staged );
		return prefab = result;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		resources.Clear();
		base.Shutdown();
	}
}
