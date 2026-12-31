using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed class GallBank( bool ship ) : ResourceLoader<GameMount>
{
	const string Fett = "entities/npcs/boba_fett", Slave = "entities/npcs/slave_i";
	internal static void Register( MountContext context )
	{
		context.Add( ResourceType.PrefabFile, Fett, new GallBank( false ) { Tags = { "npc" } } );
		context.Add( ResourceType.PrefabFile, Slave, new GallBank( true ) { Tags = { "npc" } } );
		context.Add( ResourceType.PrefabFile, GallDuel.Id, new GallDuel { Tags = { "npc" } } );
	}

	internal static GallBank Current( bool ship )
	{
		string path = ship ? "mount://sote/" + Slave + ".prefab" : "mount://sote/" + Fett + ".prefab";
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( path ) is not GallBank bank || bank.IsShutdown ) return null;
		if ( bank.Actor == null ) PrefabFile.Load( path );
		return bank.Actor == null ? null : bank;
	}

	PrefabFile prefab;
	readonly List<Resource> resources = new();
	internal LevelData.GallActor Actor { get; private set; }

	internal static GallBoss Create( bool ship, EchoEncounter encounter, LevelData.GallActor actor )
	{
		var obj = new GameObject( true, ship ? "Slave I" : "Boba Fett" );
		obj.Tags.Add( "npc" );
		obj.Tags.Add( "imperial" );
		obj.Tags.Add( "boss" );
		if ( encounter == null ) obj.AddComponent<ModelRenderer>().Model = actor.Model;
		else
		{
			obj.LocalPosition = actor.Start * PcMeshes.Scale;
			obj.LocalRotation = Rotation.FromYaw( actor.Heading );
		}
		var boss = obj.AddComponent<GallBoss>();
		boss.Role = ship ? GallBoss.ActorRole.SlaveI : GallBoss.ActorRole.Fett;
		boss.Standalone = encounter == null;
		boss.Encounter = encounter;
		return boss;
	}

	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		using var data = Host.OpenData( "DATA15.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		string name = ship ? "sote/npcs/slave" : "sote/npcs/fett";
		var pictures = new PcPictures( exe );
		var actor = level.ReadGallActor( pictures, new PcMeshes( level, pictures, name, staged ), name, ship, true );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", ship ? "Slave I" : "Boba Fett" );
		using ( builder.Scope() )
		{
			var boss = Create( ship, null, actor );
			MenuPortrait.Frame( boss.GameObject, ship ? -90 : -135 );
		}
		prefab = builder.Create();
		resources.AddRange( staged );
		Actor = actor;
		return prefab;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		Actor = null;
		resources.Clear();
		base.Shutdown();
	}
}
