using Sandbox;
using Sandbox.Mounting;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class OutriderAssets : ResourceLoader<GameMount>
{
	internal const string NameBase = "models/vehicles/outrider";
	internal const string PathName = "mount://sote/" + NameBase + ".vmdl";
	readonly List<Resource> resources = new();
	internal Model Preview, Hull, Glow, Gun, Beam, Missile;
	internal Vector3 Top, Bottom;
	internal Model[] Explosion;

	internal static OutriderAssets Current()
	{
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( PathName ) is not OutriderAssets a || a.IsShutdown ) return null;
		if ( a.Preview == null ) Model.Load( PathName );
		return a.Preview == null ? null : a;
	}

	protected override object Load()
	{
		if ( IsShutdown || Preview != null ) return Preview;
		using var data = Host.OpenData( "DATA30.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/outrider", staged );
		level.ReadOutrider( meshes, this );
		resources.AddRange( staged );
		return Preview;
	}

	protected override void Shutdown()
	{
		Preview = Hull = Glow = Gun = Beam = Missile = null;
		Explosion = null;
		resources.Clear();
		base.Shutdown();
	}
}

internal sealed partial class LevelData
{
	internal void ReadOutrider( PcMeshes meshes, OutriderAssets assets )
	{
		var groups = ReadGroups();
		var ship = groups.Single( g => g.Type == 0x53746674 );
		int p = objectOrigin + ship.Offset;
		Require( ship.Count == 1 && ship.Stride == 596 && Big( p+176 ) == 0x1000027 && Big( p+572 ) == 500 );
		int root = ReadRoot( Big( p+176 ), default ).Node;
		int selector = Pointer( Pointer( root+16 ) );
		Require( NodeInfo( selector ) == (32,3) && Word( selector+20 ) == 0 );
		var parts = DetailParts( Pointer( Pointer( selector+16 ) ) );
		Require( parts.Select( x => x.Record ).SequenceEqual( Enumerable.Range(516,24).Append(539).Append(540) ) );
		var basis = new Basis( -Vector3.Left, Vector3.Forward, Vector3.Up, default );
		var full = parts.Select( x => new Part( x.Record, basis.Compose( x.Matrix ) ) ).ToArray();
		assets.Top = full[23].Matrix.Origin * meshes.Units;
		assets.Bottom = full[24].Matrix.Origin * meshes.Units;
		const string path = "sote/outrider/";
		// Stft +B8 is the independently scaled glow. Its serialized matrix
		// is only a snapshot of a view nearly perpendicular to the engine.
		var glow = ReadRoot( Big( p+180 ), default ).Node;
		Require( glow == root + 3 * 72 && DetailParts( glow ).Single() == parts[^1] &&
			Picture( 540 ) == 441 && Word( Pointer( Record( 540 ) + 36 ) ) == 0x18 );
		assets.Hull = meshes.BuildModel( path+"body", full.Where( x => x.Record is not (539 or 540) ) );
		assets.Glow = meshes.BuildEffect( path+"glow", [new Part( 540, basis )] );
		assets.Gun = meshes.BuildModel( path+"gun", [new Part( 539,basis )] );
		var blst = groups.Single( g => g.Type == 0x426c7374 );
		var misl = groups.Single( g => g.Type == 0x4d69736c );
		Require( blst.Count == 50 && blst.Stride == 184 && misl.Count == 5 && misl.Stride == 172 );
		var beam = ReadRoot( Big( objectOrigin+blst.Offset+140 ), default );
		var missile = ReadRoot( Big( objectOrigin+misl.Offset+136 ), default );
		var b = DetailParts( Pointer( Pointer( beam.Node+16 ) ) );
		var m = DetailParts( Pointer( Pointer( missile.Node+16 ) ) );
		Require( b.Count == 1 && b[0].Record == 601 && m.Select( x => x.Record ).SequenceEqual( Enumerable.Range(513,3) ) );
		assets.Beam = meshes.BuildEffect( path+"beam", b );
		assets.Missile = meshes.BuildEffect( path+"missile", m );
		assets.Explosion = ExplosionFrames( meshes, path+"blast", 60,10,511 );
		assets.Preview = meshes.BuildModel( path+"ship", full );
	}
}
