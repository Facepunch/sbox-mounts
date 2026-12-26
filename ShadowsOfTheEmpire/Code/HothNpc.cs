using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed class HothNpc : ResourceLoader<GameMount>
{
	const string AssetPath = "entities/npcs/hoth_at_at";
	internal static void Register( MountContext context ) =>
		context.Add( ResourceType.PrefabFile, AssetPath, new HothNpc { Tags = { "npc" } } );

	internal static HothNpc Current()
	{
		var mount = Sandbox.Mounting.Directory.Get( "sote" );
		const string path = "mount://sote/" + AssetPath + ".prefab";
		if ( mount?.GetByPath( path ) is not HothNpc entry || entry.IsShutdown ) return null;
		if ( entry.Rig == null && PrefabFile.Load( path ) == null ) return null;
		return entry;
	}

	internal LevelData.HothRig Rig;
	readonly List<Resource> resources = new();
	PrefabFile prefab;
	protected override object Load()
	{
		if ( IsShutdown ) return null;
		if ( prefab != null ) return prefab;
		using var data = Host.OpenData( "DATA03.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/npcs/hoth", staged );
		Model preview = null;
		var rig = level.ReadHothWalker( meshes, model => preview = model );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "AT-AT (Hoth)" );
		using ( builder.Scope() )
		{
			var obj = new GameObject( true, "AT-AT (Hoth)" );
			obj.Tags.Add( "npc" );
			obj.Tags.Add( "sote_imperial" );
			obj.AddComponent<ModelRenderer>().Model = preview;
			MenuPortrait.Frame( obj, -90 );
			obj.AddComponent<WalkerTowTarget>();
			obj.AddComponent<HothWalker>().Standalone = true;
		}
		prefab = builder.Create();
		if ( prefab == null ) return null;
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

internal sealed partial class LevelData
{
	static Model StandingWalker( PcMeshes meshes, HothBone[] bones, List<Part>[] parts )
	{
		var matrices = new Basis[24];
		var pose = new List<Part>( 276 );
		for ( int i = 0; i < matrices.Length; i++ )
		{
			var b = bones[i];
			var frame = b.Walk[0];
			var position = frame.Position;
			if ( i == 0 ) position.y = 33.5f;
			var rotation = i == 0 ? Rotation.Identity : Rig.Rotate( frame.Angles );
			var local = new Basis( rotation.Forward*b.Scale, rotation.Left*b.Scale, rotation.Up*b.Scale, position );
			matrices[i] = b.Parent < 0 ? local : matrices[b.Parent].Compose( local );
			foreach ( var part in parts[i] ) pose.Add( new Part( part.Record, matrices[i].Compose( part.Matrix ) ) );
		}
		return meshes.BuildModel( "sote/npcs/hoth/standing", pose );
	}
}
