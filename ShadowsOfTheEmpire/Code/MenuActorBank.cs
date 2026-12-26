using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// Only the lazy loader retains DATA resources. The prefab contains identities,
// preview meshes and (for the Gladiator) the original articulated hierarchy.
internal sealed class MenuActorBank( int section, string title ) : ResourceLoader<GameMount>
{
	readonly List<Resource> resources = new();
	PrefabFile prefab;
	internal LevelData.Hunter Hunter;
	internal LevelData.GladiatorData Gladiator;
	internal Model[] Bikes;
	internal SoundEvent Motor;
	internal static void Register( MountContext context, int section, string id, string title ) =>
		context.Add( ResourceType.PrefabFile, "entities/npcs/" + id, new MenuActorBank( section, title ) { Tags = { "npc" } } );

	internal static MenuActorBank Current( string id )
	{
		string path = "mount://sote/entities/npcs/" + id + ".prefab";
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( path ) is not MenuActorBank bank || bank.IsShutdown ) return null;
		if ( bank.prefab == null ) PrefabFile.Load( path );
		return bank.prefab == null ? null : bank;
	}

	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		using var input = Host.OpenData( $"DATA{section:D2}.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( input );
		var pictures = new PcPictures( exe );
		string path = $"sote/npcs/actor{section}";
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, pictures, path, staged );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title );
		LevelData.Hunter hunter = null;
		LevelData.GladiatorData gladiator = null;
		Model[] bikes = null;
		using ( builder.Scope() )
		{
			var obj = new GameObject( true, title );
			obj.Tags.Add( "npc" );
			switch ( section )
			{
				case 10:
					obj.Tags.Add( "ig88" );
					obj.Tags.Add( "boss" );
					hunter = level.ReadHunter( meshes, path, model => obj.AddComponent<ModelRenderer>().Model = model );
					obj.AddComponent<HunterSensor>();
					obj.AddComponent<JunkHunter>().Standalone = true;
					break;
				case 17:
					obj.Tags.Add( "swoop_gang" );
					bikes = new Model[10];
					level.BuildRaceBikes( null, meshes, bikes );
					obj.AddComponent<ModelRenderer>().Model = bikes[0];
					obj.AddComponent<GangRider>();
					break;
				case 27:
					level.BuildCityActors( 27, pictures, meshes, obj, path, bossOnly: true );
					gladiator = level.BuildGladiator( obj, null, meshes, path, exe, true );
					obj.LocalPosition = Vector3.Zero;
					obj.LocalRotation = Rotation.Identity;
					break;
			}
			MenuPortrait.Frame( obj, section == 17 ? 180 : -90, section == 17 ? 20 : 8 );
		}
		var built = builder.Create();
		if ( section == 17 ) Motor = Snowspeeder.SoundFor( "badbike" );
		resources.AddRange( staged );
		(Hunter, Gladiator, Bikes) = (hunter, gladiator, bikes);
		return prefab = built;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		Hunter = null;
		Gladiator = null;
		Bikes = null;
		Motor = null;
		resources.Clear();
		base.Shutdown();
	}
}
