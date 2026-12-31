using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// Campaign uses the bound controls below. Tag 14 is a visible hierarchy, not a collision list.
	// A panel may point to the same region as its lift. Visit by region once.
	internal void BuildCityMotion( Region[] regions, PcMeshes meshes, GameObject world, string name, bool sewer = false, List<Resource> staged = null, int number = 25 )
	{
		var groups = ReadGroups();
		var info = groups.Find( x => x.Type == 0x496e666f );
		Require( info.Stride == 392 );
		if ( sewer )
		{
			var collision = new PcCollision( this, meshes.Units );
			void Install( GameObject obj, string path, bool fixedMesh )
			{
				var physics = collision.Build( $"{name}/{path}.vphys" );
				staged.Add( physics );
				var hull = obj.AddComponent<PhysicsCollider>( false );
				hull.Static = fixedMesh;
				hull.Physics = physics;
				hull.Enabled = true;
			}
			foreach ( var child in world.Children )
			{
				if ( child.GetComponent<CityPanel>() is not {} panel ) continue;
				var region = regions[panel.Region];
				var hits = GeometryFor( region, 18 );
				foreach ( int id in hits ) collision.AddPart( new Part( id, Basis.Identity ) );
				Install( child, $"switch{panel.Index}", true );
				int flags = Big( Payload( Big( objectOrigin + region.Value( 20 ) + 96 ), 52 ) + 12 );
				Require( (flags & 0x8008) is 8 or 0x8000 );
				child.AddComponent<SewerSurface>().Region = panel.Region;
				if ( (flags & 8) != 0 )
				{
					var input = child.AddComponent<SewerUse>();
					int count = 0;
					foreach ( int hit in hits )
						ReadFaces( hit, face =>
						{
							var normal = Vector3.Cross( face.B - face.A, face.C - face.A ).Normal;
							if ( count++ == 0 ) { input.A = face.A * meshes.Units; input.NormalA = normal; }
							else { input.B = face.A * meshes.Units; input.NormalB = normal; }
						} );
					Require( count == 2 );
				}
				else child.AddComponent<SewerShot>();
			}

			foreach ( var region in regions )
			{
				if ( !region.Tags.Contains( 14 ) ) continue;
				int id = region.Id;
				var obj = new GameObject( true, $"Sewer mover {id}" ) { Parent = world };
				obj.Tags.Add( "world" );
				var parts = MovingParts( region, out var at );
				obj.LocalPosition = at * meshes.Units;
				obj.AddComponent<SewerSurface>().Region = id;
				obj.AddComponent<EchoFloor>().Region = id;
				// 42AD70. Tag 13 is a type 3 group of local collision
				// records, independent of the type 1 visual and floor roots.
				int reference = region.Tags.Contains( 13 ) ? region.Value( 13 ) : 0;
				var walls = new List<Part>();
				if ( number != 26 || id != 94 )
				{
					Require( reference >> 24 == 3 );
					int node = Pointer( header + 28 ) + 20 * (reference & 0xffffff);
					Require( NodeInfo( node ).Table == 28 );
					walls = DetailParts( node );
				}
				if ( region.Tags.Contains( 15 ) )
				{
					var floors = MovingParts( region, out _, 15 );
					if ( number is 20 or 21 or 22 && floors.Count == 1 && !(number == 22 && id == 74) )
					{
						// Tag 14 already draws this cap. Keep tag 15 for floor contact.
						int cap = number == 21 && id == 6 ? 0 : 1;
						Require( walls.Count == 2 && walls[cap].Matrix == floors[0].Matrix );
						var caps = new List<Face>( 2 );
						ReadFaces( walls[cap].Record, caps.Add );
						int count = caps.Count;
						ReadFaces( floors[0].Record, caps.Add );
						Require( count > 0 && caps.Count == 2 * count );
						for ( int j = 0; j < count; ++j ) Require( caps[j] == caps[j + count] );
						walls.RemoveAt( cap );
					}
					if ( number == 25 && id == 143 )
					{
						// Records 1823 (wall list) and 1822 (floor list)
						// are the identical upward quad. Cook the cap once.
						Require( walls.Count == 2 && floors.Count == 1 &&
							walls[0].Matrix == floors[0].Matrix &&
							Word( Record( walls[0].Record ) + 36 ) == Word( Record( floors[0].Record ) + 36 ) );
						var faces = new List<Face>( 2 );
						ReadFaces( walls[0].Record, faces.Add );
						ReadFaces( floors[0].Record, faces.Add );
						Require( faces.Count == 2 && faces[0].Corners == 4 && faces[0] == faces[1] );
						walls.RemoveAt( 0 );
					}
					foreach ( var floor in floors ) collision.AddPart( floor, true );
					// 47C134..16D applies the same pose to both roots.
					// 49F11A..15A enables both. R143 already owns its cap.
					if ( number == 25 && id != 143 || number == 21 && id is 109 or 110 || number == 22 && id == 74 )
						parts.AddRange( floors );
				}
				obj.AddComponent<ModelRenderer>().Model = meshes.BuildModel( $"{name}/moving{id}", parts );
				foreach ( var part in walls ) collision.AddPart( part );
				// PC tag 25 adds its own displacement. Move the static shape
				// immediately so MoveMode cannot add keyframe velocity as well.
				if ( !collision.Empty ) Install( obj, $"moving{id}", number == 25 && region.Tags.Contains( 25 ) );
				if ( !region.Tags.Contains( 20 ) ) continue;
				var target = Resolve( groups, region.Value( 20 ) );
				bool door = target.Type == 0x446f6f72;
				if ( !door && (Big( Payload( Big( objectOrigin + region.Value( 20 ) + 96 ), 52 ) + 12 ) & 0x40) == 0 ) continue;
				Require( door || target.Type == 0x496e666f );
				var input = obj.AddComponent<SewerDoor>();
				input.Index = target.Index + (door ? info.Count : 0);
				input.SoundOrigin = region.Point * meshes.Units;
				input.Reopen = door;
			}
			return;
		}
		var rotors = new Dictionary<int, int>();
		for ( int i = 0; i < info.Count; ++i )
		{
			int p = objectOrigin + info.Offset + i * info.Stride;
			if ( (Big( p + 100 ) >> 16) != 0 || Big( p + 156 ) != 0x10000 ||
				Big( p + 160 ) < 0 || Big( p + 184 ) != unchecked((int)0xc0800000) ) continue;
			int id = Big( Payload( Big( p + 96 ), 52 ) - 4 );
			Require( (uint)id < regions.Length && regions[id].Tags.Contains( 14 ) );
			rotors.Add( id, p );
		}

		foreach ( var region in regions )
		{
			if ( !region.Tags.Contains( 14 ) ) continue;
			var root = ReadRoot( region.Value( 14 ), default );
			var obj = new GameObject( true, $"City moving region {region.Id}" ) { Parent = world };
			IEnumerable<Part> parts;
			if ( rotors.TryGetValue( region.Id, out int p ) )
			{
				// The serialized root already has the previous rotation. Exclude
				// that matrix when applying the absolute Info angle.
				parts = MovingParts( region, out _ );
				var rotor = obj.AddComponent<CityRotor>();
				rotor.Pivot = Position( p + 104, true ) * meshes.Units;
				rotor.Rest = Position( p + 116, true ) * meshes.Units;
				rotor.Axis = Position( p + 140, true );
				rotor.Speed = BitConverter.Int32BitsToSingle( Big( p + 164 ) );
				rotor.InitialAngle = BitConverter.Int32BitsToSingle( Big( p + 172 ) );
				rotor.SetAngle( rotor.InitialAngle );
			}
			else
			{
				// Preserve the complete serialized pose for scripted movers.
				parts = DetailParts( root.Node );
			}
			if ( number == 25 && region.Id != 143 && region.Tags.Contains( 15 ) )
			{
				var floors = rotors.ContainsKey( region.Id ) ? MovingParts( region, out _, 15 )
					: DetailParts( ReadRoot( region.Value( 15 ), default ).Node );
				parts = parts.Concat( floors );
			}
			obj.AddComponent<ModelRenderer>().Model = meshes.BuildModel( $"{name}/moving{region.Id}", parts );
		}
	}
}

public sealed class CityRotor : Component
{
	[Property] public Vector3 Pivot { get; set; }
	[Property] public Vector3 Rest { get; set; }
	[Property] public Vector3 Axis { get; set; }
	[Property] public float Speed { get; set; }
	[Property] public float InitialAngle { get; set; }
	float angle;
	protected override void OnStart() => SetAngle( InitialAngle );

	internal void SetAngle( float degrees )
	{
		angle = degrees;
		LocalRotation = Rotation.FromAxis( Axis, degrees );
		LocalPosition = Pivot + LocalRotation * (Rest - Pivot);
	}

	// PC 47B3DD, 47BB35. Only unlocked no-stop rotations are installed.
	protected override void OnFixedUpdate() => SetAngle( angle + Speed * Time.Delta );
}
