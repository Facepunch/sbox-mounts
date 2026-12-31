using Sandbox;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal Part[] SpeederParts()
	{
		var groups = ReadGroups();
		var spdr = groups.Single( x => x.Type == 0x53706472 );
		Require( spdr.Count == 4 && spdr.Stride == 604 );
		int p = objectOrigin + spdr.Offset;
		Require( Big( p + 108 ) == 1 && Big( p + 172 ) == 0x0100004a );
		var root = ReadRoot( Big( p + 172 ), Position( p + 4, true ) );
		Require( NodeInfo( root.Node ) == (20,3) );
		int list = Pointer( root.Node + 16 );
		int active = Pointer( list );
		Require( (uint)Word( active ) >> 24 == 255 && Word( Pointer( list + 4 ) ) == 0x5064
			&& Word( Pointer( list + 8 ) ) == 0x5064 );
		var parts = DetailParts( active );
		Require( parts.Count == 29 && parts.Select( x => x.Record ).SequenceEqual( Enumerable.Range( 38, 29 ) ) );
		// Bake PC +Y forward into Sandbox +X so preview and live bounds agree.
		var basis = new Basis( -Vector3.Left, Vector3.Forward, Vector3.Up, Vector3.Zero );
		return parts.Select( part => new Part( part.Record, basis.Compose( part.Matrix ) ) ).ToArray();
	}

	internal (Model Hull, Model Beam, int Shots, Model Cable, Model Body, SpeederPanel[] Panels) LoadSpeeder( PcMeshes meshes )
	{
		var parts = SpeederParts();
		var hull = meshes.BuildModel( "sote/spdr/pilot", parts );
		var body = meshes.BuildModel( "sote/spdr/body", parts.Take(25) );
		var panels = new SpeederPanel[4];
		// 4790B5: saved nodes 80,78,76,75 in +B4 order. Keep the canted
		// upper hinges in the saved basis and rotate about its local X.
		for ( int i = 0; i < 4; i++ )
		{
			var (record, matrix) = parts[28-i];
			var model = meshes.BuildModel( $"sote/spdr/panel{record}",
				[new Part( record, matrix with { Origin = Vector3.Zero } )] );
			panels[i] = new( model, matrix.Origin * PcMeshes.Scale, matrix.X.Normal );
		}
		var groups = ReadGroups();
		var blst = groups.Single( x => x.Type == 0x426c7374 );
		Require( blst.Count == 72 && blst.Stride == 184 );
		var indices = Enumerable.Range( 0, blst.Count ).Where( i =>
			Big( objectOrigin + blst.Offset + i * blst.Stride + 92 ) == 0 ).ToArray();
		Require( indices.Length == 30 && indices[0] == 10 );
		var shot = ReadRoot( Big( objectOrigin + blst.Offset + blst.Stride * indices[0] + 140 ), default );
		int shotRecord = ModelGeometry( shot ).Single();
		Require( shotRecord == 35 );
		return (hull, meshes.BuildModel( "sote/spdr/shot", [new Part( shotRecord, Basis.Identity )] ), indices.Length,
			meshes.BuildModel( "sote/spdr/cable", [new Part( ModelGeometry( ReadRoot(
				Big( objectOrigin + blst.Offset + 40 * blst.Stride + 140 ), default ) ).Single(), Basis.Identity )] ), body, panels);
	}
}
