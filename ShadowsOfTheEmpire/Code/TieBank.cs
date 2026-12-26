using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class TieBank : ResourceLoader<GameMount>
{
	const string Id = "entities/npcs/tie_fighter";
	internal const string FighterPath = "mount://sote/" + Id + ".prefab";
	const string ViperId = "entities/npcs/starviper";
	internal bool Viper { get; init; }
	internal static void Register( MountContext context )
	{
		context.Add( ResourceType.PrefabFile, Id, new TieBank { Tags = { "npc" } } );
		context.Add( ResourceType.PrefabFile, ViperId, new TieBank { Viper = true, Tags = { "npc" } } );
	}

	internal static TieBank Current( bool viper = false )
	{
		string File = "mount://sote/" + (viper ? ViperId : Id) + ".prefab";
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( File ) is not TieBank bank || bank.IsShutdown ) return null;
		if ( bank.Near == null ) PrefabFile.Load( File );
		return bank.Near == null ? null : bank;
	}

	PrefabFile prefab;
	readonly List<Resource> resources = new();
	internal Model Near, Beam;
	internal SoundEvent Pass, Gun, Hit, Death, Crash;

	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		using var file = Host.OpenData( "DATA30.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( file );
		var staged = new List<Resource>();
		string title = Viper ? "StarViper" : "TIE Fighter";
		var meshes = new PcMeshes( level, new PcPictures( exe ), Viper ? "sote/npcs/viper" : "sote/npcs/tie", staged );
		var (near,beam) = level.ReadTie( meshes, Viper );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", title );
		using ( builder.Scope() )
		{
			var obj = new GameObject( true, title );
			obj.Tags.Add( "npc" );
			obj.Tags.Add( Viper ? "xizor" : "imperial" );
			obj.AddComponent<ModelRenderer>().Model = near;
			MenuPortrait.Frame( obj, -90 );
			obj.AddComponent<TieFighter>().Viper = Viper;
		}
		var result = builder.Create();
		Pass = Snowspeeder.SoundFor( "tie_by1" );
		// The scene mix uses one smooth distance envelope. Keep spatial panning.
		if ( Pass != null ) { Pass.DistanceAttenuation = false; Pass.Distance = TieFighter.Hearing; }
		Gun = Snowspeeder.SoundFor( Viper ? "trbolasr" : "ti_ls04" );
		Hit = Snowspeeder.SoundFor( "ex-tiny1" );
		Death = Snowspeeder.SoundFor( "ex-lrg1" );
		Crash = Snowspeeder.SoundFor( "bikehit2" );
		resources.AddRange( staged );
		(Near,Beam) = (near,beam);
		return prefab = result;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		Near = Beam = null;
		Pass = Gun = Hit = Death = Crash = null;
		resources.Clear();
		base.Shutdown();
	}
}

internal sealed partial class LevelData
{
	internal (Model,Model) ReadTie( PcMeshes meshes, bool viper )
	{
		var groups = ReadGroups();
		var fighters = groups.Single( g => g.Type == 0x54696546 );
		int p = objectOrigin + fighters.Offset;
		Require( fighters.Stride == 348 && fighters.Count == 17 && Big( p+108 ) == 1 && Big( p+144 ) == 0x100000d );
		if ( viper )
		{
			p += 7 * fighters.Stride;
			Require( Big( p+108 ) == 2 );
		}
		var root = ReadRoot( Big( p+144 ), default ).Node;
		var near = DetailParts( Pointer( Pointer( root+16 ) ) );
		var far = DetailParts( Pointer( Pointer( root+16 )+4 ) );
		if ( !viper ) Require( near.Select( part => part.Record ).SequenceEqual( Enumerable.Range(413,9) ) &&
			far.Select( part => part.Record ).SequenceEqual( Enumerable.Range(422,3) ) );
		var blasts = groups.Single( g => g.Type == 0x426c7374 );
		int count = 0, link = 0;
		for ( int i = 0; i < blasts.Count; ++i )
		{
			int slot = objectOrigin + blasts.Offset + i * blasts.Stride;
			if ( (Big( slot+92 ) & 15) != 1 ) continue;
			link = Big( slot+140 );
			count++;
		}
		var bolt = ReadRoot( link, default );
		var beam = DetailParts( Pointer( Pointer( bolt.Node+16 ) ) );
		Require( count == 10 && beam.Count == 1 && beam[0].Record == 602 && Picture( 602 ) == 634 );
		string path = viper ? "sote/npcs/viper/" : "sote/npcs/tie/";
		return (meshes.BuildModel( path+"near", near ),
			meshes.BuildEffect( path+"bolt", beam ));
	}
}
