using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed class StarDestroyerBank : ResourceLoader<GameMount>
{
	const string Key = "entities/npcs/star_destroyer";
	internal const string Asset = "mount://sote/" + Key + ".prefab";
	internal static void Register( MountContext context ) =>
		context.Add( ResourceType.PrefabFile, Key, new StarDestroyerBank { Tags = { "npc" } } );

	internal static StarDestroyerBank Current()
	{
		if ( Sandbox.Mounting.Directory.Get( "sote" )?.GetByPath( Asset ) is not StarDestroyerBank bank || bank.IsShutdown ) return null;
		if ( bank.prefab == null ) PrefabFile.Load( Asset );
		return bank.prefab == null ? null : bank;
	}
	PrefabFile prefab;
	readonly List<Resource> assets = new();
	internal Model Hull { get; private set; }
	internal Model Beam { get; private set; }
	internal PhysicsGroupDescription Solid { get; private set; }
	internal PhysicsGroupDescription MenuSolid { get; private set; }
	SoundEvent surfaceHit;
	internal SoundEvent Rumble { get; private set; }
	internal SoundEvent SurfaceHit => surfaceHit ??= Snowspeeder.SoundFor( "ex-tiny1" );
	internal bool Retired => IsShutdown || prefab == null;

	protected override object Load()
	{
		if ( IsShutdown || prefab != null ) return prefab;
		using var data = Host.OpenData( "DATA30.DLL" );
		using var exe = Host.OpenData( "Shadows.exe" );
		var level = LevelData.Read( data );
		var staged = new List<Resource>();
		var meshes = new PcMeshes( level, new PcPictures( exe ), "sote/destroyer", staged );
		var (hull, beam, solid, menuSolid, preview) = level.DestroyerModels( meshes );
		staged.Add( solid );
		staged.Add( menuSolid );
		var builder = new PrefabBuilder().WithName( Path ).WithMetadata( "Title", "Star Destroyer" );
		using ( builder.Scope() )
		{
			var owner = Battery( null, true );
			owner.GetComponent<ModelRenderer>().Model = preview;
			MenuPortrait.Frame( owner.GameObject, -90, 30 );
			owner.GameObject.AddComponent<DestroyerPlacement>();
		}
		var result = builder.Create();
		assets.AddRange( staged );
		Rumble = Snowspeeder.SoundFor( "destroyer_rumble" );
		if ( Rumble != null )
		{
			Rumble.MinDistance = 500 * PcMeshes.Scale;
			Rumble.Distance = 1000 * PcMeshes.Scale;
		}
		(Hull, Beam, Solid, MenuSolid) = (hull, beam, solid, menuSolid);
		return prefab = result;
	}

	internal static StarDestroyer Battery( GameObject parent, bool menu )
	{
		var actor = new GameObject( true, "Star Destroyer" );
		if ( parent.IsValid() ) actor.Parent = parent;
		actor.LocalPosition = menu ? Vector3.Zero : DestroyerGun.Anchor * PcMeshes.Scale;
		actor.LocalRotation = Rotation.Identity;
		actor.Tags.Add( "npc" );
		actor.Tags.Add( "imperial" );
		actor.AddComponent<ModelRenderer>();
		var gun = actor.AddComponent<StarDestroyer>();
		gun.Standalone = menu;
		return gun;
	}

	protected override void Shutdown()
	{
		if ( prefab != null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
		Hull = Beam = null;
		Solid = MenuSolid = null;
		surfaceHit = Rumble = null;
		assets.Clear();
		base.Shutdown();
	}
}

internal sealed partial class LevelData
{
	int DestroyerRoot()
	{
		var ship = ReadGroups().Single( x => x.Type == 0x53746674 );
		Require( ship.Count == 1 && ship.Stride == 596 && Big( objectOrigin + ship.Offset + 468 ) == 0x100000c );
		return ReadRoot( 0x100000c, default ).Node;
	}

	internal (Model Hull, Model Beam, PhysicsGroupDescription Solid, PhysicsGroupDescription MenuSolid, Model Preview) DestroyerModels( PcMeshes meshes )
	{
		// 415F12 installs identity on 1.12 beneath the x16 matrix 2.0.
		// Rebase into battery space exactly once. Keep the station sibling out.
		int root = DestroyerRoot(), parent = Pointer( header + 24 );
		Require( NodeInfo( parent ) == (24, 2) && Pointer( Pointer( parent + 16 ) + 4 ) == root );
		var basis = new Basis( Position( parent + 20 ), Position( parent + 32 ), Position( parent + 44 ),
			Position( parent + 56 ) - DestroyerGun.Anchor );
		Require( basis.X == Vector3.Forward * 16 && basis.Y == Vector3.Left * 16 && basis.Z == Vector3.Up * 16 );
		var parts = DetailParts( root ).Select( p => new Part( p.Record, basis.Compose( p.Matrix ) ) ).ToArray();
		Require( parts.Select( p => p.Record ).SequenceEqual( Enumerable.Range( 381, 32 ) ) );
		var collision = new PcCollision( this, meshes.Units );
		foreach ( var part in parts ) collision.AddPart( part );
		var blst = ReadGroups().Single( x => x.Type == 0x426c7374 );
		Require( blst.Count == 50 && blst.Stride == 184 );
		for ( int i = 26; i < 42; ++i )
			Require( Big( objectOrigin + blst.Offset + i * blst.Stride + 140 ) == 0x1000067 + i );
		int shot = ReadRoot( 0x1000081, default ).Node;
		var bolt = DetailParts( Pointer( Pointer( shot + 16 ) ) );
		Require( bolt.Count == 1 && bolt[0].Record == 603 && Picture( 603 ) == 634 );
		// GetLocalBounds ignores a child renderer's scale for spawn placement.
		// Bake the placement-only model with the same textures and triangles.
		const float s = DestroyerPlacement.PreviewScale;
		var scale = new Basis( Vector3.Forward*s, Vector3.Left*s, Vector3.Up*s, default );
		var preview = meshes.BuildModel( "sote/destroyer/preview",
			parts.Select( p => new Part( p.Record, scale.Compose( p.Matrix ) ) ) );
		var (solid, menuSolid) = collision.BuildPair( "sote/destroyer/hull.vphys", "sote/destroyer/menu.vphys" );
		return (meshes.BuildModel( "sote/destroyer/hull", parts ),
			meshes.BuildEffect( "sote/destroyer/bolt", bolt ), solid, menuSolid, preview);
	}

	internal StarDestroyer BuildStarDestroyer( GameObject world, PcMeshes meshes )
	{
		DestroyerRoot();
		var bank = StarDestroyerBank.Current();
		Require( bank != null && meshes.Units == PcMeshes.Scale );
		var gun = StarDestroyerBank.Battery( world, false );
		gun.GetComponent<ModelRenderer>().Model = bank.Hull;
		// Region 1 tag 3 and tag 9 include 2.0. Static world collision is
		// separate from NPC sensing. Stft +240 is not hull durability.
		var hull = new GameObject( true, "Skyhook 1.12 collision" ) { Parent = world };
		hull.LocalPosition = gun.LocalPosition;
		hull.LocalRotation = Rotation.Identity;
		hull.Tags.Add( "world" );
		var collider = hull.AddComponent<PhysicsCollider>( false );
		collider.Static = true;
		collider.Physics = bank.Solid;
		collider.Enabled = true;
		gun.CollisionBody = hull;
		return gun;
	}

	internal ChaseDestroyer BuildChaseDestroyer( GameObject world, PcMeshes meshes )
	{
		var chor = ReadGroups().Single( x => x.Type == 0x43686f72 );
		int p = objectOrigin + chor.Offset;
		Require( chor.Count == 1 && chor.Stride == 372 && Big( p + 340 ) == 0x1000003 && Big( p + 344 ) == 0x1000004 );
		GameObject Make( int id, int first, int count )
		{
			var root = ReadRoot( Big( p + id ), default );
			var parts = DetailParts( Pointer( Pointer( root.Node + 16 ) ) );
			Require( parts.Select( part => part.Record ).SequenceEqual( Enumerable.Range( first, count ) ) );
			var child = new GameObject( false, $"Chor 1.{(id == 340 ? 3 : 4)}" ) { Parent = world };
			child.AddComponent<ModelRenderer>().Model = meshes.BuildModel( $"sote/skyhook/chor_{id}", parts );
			return child;
		}
		var chase = world.AddComponent<ChaseDestroyer>();
		chase.Destroyer = Make( 340, 0, 32 );
		chase.Companion = Make( 344, 32, 312 );
		return chase;
	}
}

internal struct DestroyerApproach
{
	internal bool Armed;
	internal float X, Size, Companion;
	internal bool Step( int node, float distance )
	{
		// 4044FE..404749. +15C excludes the DATA06 node gun.
		if ( node == 79 ) Armed = true;
		if ( !Armed ) return false;
		Companion = Math.Clamp( 1 - distance * .00025f, .001f, 1 );
		X = -3000 + (distance - 1500) * 2.5f;
		Size = distance > 4000 ? (5000 - distance) * .001f : 1;
		return node == 30;
	}
}

public sealed class ChaseDestroyer : Component
{
	[Property] public GameObject Destroyer { get; set; }
	[Property] public GameObject Companion { get; set; }
	DestroyerApproach approach;

	internal bool StepChase( Vector3 chorPcPosition, int node )
	{
		if ( !Networking.IsHost || !Destroyer.IsValid() || !Companion.IsValid() ) return false;
		var anchor = new Vector3( -3000, 0, 200 );
		bool finish = approach.Step( node, (anchor - chorPcPosition).Length );
		Restore( Sample );
		return finish;
	}

	internal Vector4 Sample => new( approach.X, approach.Size, approach.Companion, approach.Armed ? 1 : 0 );

	internal void Restore( Vector4 sample )
	{
		if ( !Destroyer.IsValid() || !Companion.IsValid() ) return;
		Companion.Enabled = Destroyer.Enabled = sample.w != 0;
		if ( sample.w == 0 ) return;
		var anchor = new Vector3( -3000, 0, 200 );
		Companion.LocalPosition = anchor * PcMeshes.Scale;
		Companion.LocalRotation = Rotation.Identity;
		Companion.LocalScale = Vector3.One * sample.z;
		Destroyer.LocalPosition = anchor.WithX( sample.x ) * PcMeshes.Scale;
		Destroyer.LocalRotation = Rotation.FromYaw( 90 );
		Destroyer.LocalScale = Vector3.One * sample.y;
	}
}
