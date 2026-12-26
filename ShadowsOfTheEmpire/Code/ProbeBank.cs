using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class ProbeBank : ResourceLoader<GameMount>
{
	const string Asset = "entities/npcs/probe_droid";
	internal static void Register( MountContext context ) =>
		context.Add( ResourceType.PrefabFile, Asset, new ProbeBank { Tags = { "npc" } } );

	internal static ProbeBank Current()
	{
		const string path = "mount://sote/" + Asset + ".prefab";
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( path ) is not ProbeBank entry || entry.IsShutdown ) return null;
		if ( entry.Body == null ) PrefabFile.Load( path );
		return entry.Body == null ? null : entry;
	}

	PrefabFile prefab;
	readonly List<Resource> resources = new();
	internal Model Body, Head;
	internal SoundEvent Alarm, Loop, Shot;
	internal float Height;
	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		using var stream = Host.OpenData( "DATA03.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var data = LevelData.Read( stream );
		var staged = new List<Resource>();
		const string name = "sote/npcs/probe";
		var meshes = new PcMeshes( data, new PcPictures( exe ), name, staged );
		var (body, head, preview, height) = data.ReadProbe( meshes, name );
		var builder = new PrefabBuilder().WithName( Asset ).WithMetadata( "Title", "Imperial Probe Droid" );
		using ( builder.Scope() )
		{
			var obj = new GameObject( true, "Imperial Probe Droid" );
			obj.Tags.Add( "npc" );
			obj.Tags.Add( "imperial" );
			obj.AddComponent<ModelRenderer>().Model = preview;
			MenuPortrait.Frame( obj, -90 );
			obj.AddComponent<ProbeDroid>();
		}
		Alarm = Snowspeeder.SoundFor( "probalrm" );
		Loop = Snowspeeder.SoundFor( "probe-1" );
		Shot = Snowspeeder.SoundFor( "probfir3" );
		prefab = builder.Create();
		resources.AddRange( staged );
		Body = body;
		Head = head;
		Height = height;
		return prefab;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		Body = Head = null;
		Alarm = Loop = Shot = null;
		resources.Clear();
		base.Shutdown();
	}
}

internal sealed partial class LevelData
{
	internal (Model Body, Model Head, Model Preview, float Height) ReadProbe( PcMeshes meshes, string name )
	{
		var group = ReadGroups().Single( g => g.Type == 0x50524254 );
		Require( group.Count == 4 && group.Stride == 532 );
		int p = objectOrigin + group.Offset;
		Require( Big( p+316 ) == 0 && Big( p+236 ) == 0x10000ea && Big( p+240 ) == 0x10000ec );
		var root = ReadRoot( Big( p+236 ), Position( p+76, true ) );
		var head = ReadRoot( Big( p+240 ), default );
		// Bake shared static joints relative to the actor, undoing the saved
		// head yaw so the 28-step oscillator can drive it per instance.
		var pose = ReadPose( new Troop( 0, group.Offset, -1, default, root, head.Node ) );
		var parts = new List<Part>();
		var dome = new List<Part>();
		var preview = new List<Part>();
		var x = Position( root.Node+20 );
		var y = Position( root.Node+32 );
		Require( x.x > 0 && y.y > 0 && x.y == 0 && y.x == 0 );
		var inverse = new Basis( Vector3.Forward / x.x, Vector3.Left / y.y, Vector3.Up, default );
		var pivot = Vector3.Up * 4;
		var spin = Position( head.Node+20 );
		var undo = new Basis( new Vector3( spin.x,-spin.y,0 ), new Vector3( spin.y,spin.x,0 ), Vector3.Up, default );
		float height = System.BitConverter.Int32BitsToSingle( Big( p + 308 ) );
		Require( height == 20 && pose.Parts.Count == 31 );
		foreach ( var part in pose.Parts )
		{
			var local = inverse.Compose( part.Matrix with { Origin = part.Matrix.Origin - root.Translation } );
			if ( part.Joint is >= 1 and <= 4 )
			{
				var relative = undo.Compose( local with { Origin = local.Origin - pivot } );
				dome.Add( new( part.Record, relative ) );
				local = relative with { Origin = relative.Origin + pivot };
			}
			else parts.Add( new( part.Record, local ) );
			preview.Add( new( part.Record, local with { Origin = local.Origin + Vector3.Up * height } ) );
		}
		Require( dome.Count == 4 );
		return (meshes.BuildModel( name+"/body", parts ), meshes.BuildModel( name+"/head", dome ),
			meshes.BuildModel( name+"/preview", preview ), height * PcMeshes.Scale);
	}
}
