using Sandbox;
using System.Linq;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// The level owns all models. Only the campaign passes an encounter.
	// Each Palace bank has its own slot table, including the DATA26 commando.
	internal Rig BuildCityActors( int number, PcPictures pictures, PcMeshes meshes, GameObject world, string name,
		EchoEncounter combat = null, Rig[] palaceRigs = null, bool bossOnly = false )
	{
		bool freighter = number is 20 or 21 or 22;
		bool palace = number is 26 or 27;
		if ( combat != null && palace ) Require( palaceRigs?.Length == 6 );
		var groups = ReadGroups();
		var rigs = new Dictionary<int, Rig>();
		var leaves = new Dictionary<int, Model>();
		var path = new HashSet<int>();
		foreach ( var group in groups )
		{
			bool troop = group.Type == 0x54726f70;
			bool boss = group.Type == 0x426f7373;
			if ( freighter && !troop && !boss && group.Type != 0x47756e21 ) continue;
			if ( bossOnly && !boss ) continue;
			bool patrol = group.Type == 0x50617472;
			if ( !troop && !boss && !patrol && group.Type != 0x47756e21 ) continue;
			Require( group.Stride == (troop ? 288 : boss ? 1992 : patrol ? 368 : 292) );
			for ( int i = 0; i < group.Count; i++ )
			{
				int offset = group.Offset + group.Stride * i;
				int p = objectOrigin + offset;
				int link = Big( p + (boss ? 112 : 108) );
				var obj = Resolve( groups, link );
				int q = Payload( link, 160 );
				Require( obj.Type == Dfob && Big( q + 148 ) == offset );
				var anchor = Position( q + 76, true );
				bool parked = (Big( p ) & 0x1000) != 0;
				Require( parked == (anchor.z == -2000) );
				if ( parked ) continue;
				int reference = Big( p + (boss ? 172 : patrol ? 340 : 280) );
				Require( Big( q + 128 ) == reference );
				var root = ReadRoot( reference, anchor );
				string tag = troop ? "Trop" : boss ? "Boss" : patrol ? "Patr" : "Gun!";
				var actor = bossOnly ? world : new GameObject( true, $"City {tag} {i} Dfob {obj.Index}" ) { Parent = world };
				int kind = Big( p + 112 ) & 15;
				if ( troop && kind != 1 )
				{
					// Palace A slots 4..6 use a second rifleman geometry set.
					int key = number == 26 && i is >= 4 and <= 6 ? 5 : number == 22 && i < 2 ? 1 : kind;
					var slot = new Troop( i, offset, obj.Index, anchor, root, ReadRoot( Big( p + 164 ), anchor ).Node );
					if ( !rigs.TryGetValue( key, out var rig ) )
						rigs.Add( key, rig = BuildRig( slot, pictures, meshes, $"{name}/rig{key}" ) );
					actor.LocalPosition = anchor * meshes.Units;
					actor.LocalRotation = Rotation.FromYaw( ActorValue( slot, 16 ) + 180 );
					if ( combat != null )
					{
						Require( (palace ? kind is 0 or 3 or 4 : (number == 25 || freighter) && kind == 0) && Big( q + 152 ) == 0 );
						if ( palace || freighter ) palaceRigs[key] = rig;
						// MapInstance spawns independent Object roots on the host.
						// Retain the authored encounter link for host simulation only.
						actor.SetParent( null, true );
						actor.NetworkMode = NetworkMode.Object;
						actor.Tags.Add( "npc" );
						actor.Tags.Add( freighter || key == 5 ? "imperial" : "xizor" );
						var ai = actor.AddComponent<EchoCombat>();
						ai.Encounter = combat;
						ai.Level = number;
						if ( freighter )
						{
							ai.Campaign = true;
							// R78, R9C. Preserve the loaded chase without re-entering
							// state 2 (which would roll a replacement R80 timer).
							ai.InitialPursuit = Big( p + 116 ) == 2;
							Require( ai.InitialPursuit == (number == 20 && i < 3) );
							if ( ai.InitialPursuit ) Require( Resolve( groups, Big( p + 152 ) ).Type == 0x48756d6e );
						}
						ai.ActorIndex = i;
						ai.CityRig = key;
						ai.DroidKind = kind;
						ai.Health = ai.StartHealth = ActorValue( slot, 120 );
						ai.IdleDelay = ActorValue( slot, 124 );
						ai.SightSquared = ActorValue( slot, 132 );
						ai.CloseSquared = ActorValue( slot, 140 );
						ai.FarSquared = ActorValue( slot, 144 );
						ai.SilentHurt = SilentHurt( slot );
						ai.Dfob = obj.Index;
						// 4A16B6..4A16FD. Both Palace rifle shapes use class
						// zero at Jedi difficulty. Classes 3 and 4 force factor 1.
						ai.BoltDamage = freighter ? 12 : kind == 0 ? 15 : 10;
						ai.AddHull();
						continue;
					}
					var joints = rig.Attach( actor, false );
					for ( int j = 0; j < joints.Length; ++j )
					{
						joints[j].LocalRotation = rig.Orient( j, rig.Clips[Move.Idle][j][0] );
						if ( j == 0 ) joints[j].LocalPosition = rig.Heights[Move.Idle][0];
						else if ( rig.Translations != null ) joints[j].LocalPosition = rig.Translations[Move.Idle][j][0];
					}
					continue;
				}
				// The five tethered elements have identity roots. Keep their
				// distinct Dfob anchors instead of stacking them at the common base.
				if ( troop && (Big( p + 112 ) & 0x300) != 0 ) actor.LocalPosition = anchor * meshes.Units;
				int budget = geometry / 20;
				Visit( root.Node, actor, ref budget );
				if ( combat == null || tag != "Gun!" ) continue;
				var frame = actor.Children.Single();
				var barrel = frame.Children.Single( c => c.Name == $"Node {ReadRoot( Big( p + 284 ), default ).Node}" );
				actor.LocalPosition = frame.LocalPosition;
				actor.LocalRotation = frame.LocalRotation;
				frame.LocalPosition = Vector3.Zero;
				frame.LocalRotation = Rotation.Identity;
				actor.Tags.Add( "npc" );
				if ( freighter ) actor.Tags.Add( "imperial" );
				if ( palace ) actor.Tags.Add( "xizor" );
				var gun = actor.AddComponent<CityGun>();
				gun.Combat = combat;
				gun.Dfob = obj.Index;
				gun.Barrel = barrel;
				gun.Bits = Big( p + 112 );
				gun.InitialHealth = Big( p + 124 );
				float F( int field ) => BitConverter.Int32BitsToSingle( Big( p + field ) );
				gun.Delay = F( 128 );
				gun.Height = F( 156 );
				// 494CA8 reads the barrel matrix, not the previous goal at
				// +132. In Palace B the two start at ~18.3 and 180 degrees.
				gun.InitialAim = new Vector2( MathF.Atan2( F( 212 ), F( 208 ) ) * (180 / MathF.PI),
					MathF.Asin( F( 232 ) ) * (180 / MathF.PI) );
				Require( Big( p + 120 ) == 3 && F( 160 ) == 100 && F( 164 ) == 100 &&
					Big( p + 152 ) == 0 && Big( q + 152 ) == 0 && Position( p + 256, true ) == Vector3.Zero );
				var hull = actor.AddComponent<HullCollider>( false );
				hull.Type = HullCollider.PrimitiveType.Cylinder;
				hull.Height = (F( 104 ) - F( 100 )) * meshes.Units;
				hull.Radius = F( 92 ) * meshes.Units;
				hull.Center = Vector3.Up * ((F( 104 ) + F( 100 )) * meshes.Units * .5f);
				hull.Enabled = true;
				for ( int selector = 0; selector < 2; selector++ )
				{
					if ( (gun.Bits & (1 << selector)) == 0 ) continue;
					int key = Big( p + 272 + 4 * selector );
					Require( key >> 24 == 4 );
					int at = Pointer( header + 32 ) + 24 * (key & 0xffffff);
					Require( NodeInfo( at ).Count == 2 );
					var remains = new GameObject( false, $"Destroyed selector {selector}" ) { Parent = actor };
					Visit( Pointer( Pointer( at + 16 ) + 4 ), remains, ref budget );
					if ( selector == 0 ) gun.Wreck = remains;
					else gun.Spent = remains;
				}
			}
		}

		return combat == null ? null : rigs[0];

		void Visit( int node, GameObject parent, ref int budget )
		{
			Require( --budget >= 0 && path.Count < 64 && path.Add( node ) );
			var (table, count) = NodeInfo( node );
			if ( table is 20 or 24 )
			{
				var x = Position( node + 20 );
				var y = Position( node + 32 );
				var z = Position( node + 44 );
				Require( x.Length > 0 && y.Length > 0 && z.Length > 0 && Vector3.Dot( Vector3.Cross( x.Normal, y.Normal ), z.Normal ) > .999f );
				var joint = new GameObject( true, $"Node {node}" ) { Parent = parent };
				joint.LocalPosition = Position( node + 56 ) * meshes.Units;
				joint.LocalRotation = Rotation.LookAt( x.Normal, z.Normal );
				joint.LocalScale = new Vector3( x.Length, y.Length, z.Length );
				parent = joint;
			}
			if ( table == 36 && count > 0 )
			{
				if ( !leaves.TryGetValue( node, out var model ) )
					leaves.Add( node, model = meshes.BuildModel( $"{name}/leaf{node}", DetailParts( node ) ) );
				new GameObject( true, $"Mesh {node}" ) { Parent = parent }.AddComponent<ModelRenderer>().Model = model;
			}
			else
			{
				if ( table == 32 ) count = Math.Min( count, 1 );
				for ( int i = 0; i < count; ++i ) Visit( Pointer( Pointer( node + 16 ) + i * 4 ), parent, ref budget );
			}
			path.Remove( node );
		}
	}
}

public sealed class CityMusic : Component
{
	[Property] public int Track { get; set; }
	SoundHandle handle;

	internal void Boss()
	{
		if ( Track == 12 ) return;
		Track = 12;
		handle?.Stop();
		handle = EchoEncounter.StartMusic( "12" );
	}

	protected override void OnEnabled()
	{
		if ( Scene.IsEditor || Track is not (9 or 10 or 11 or 12) ) return;
		var file = SoundFile.Load( $"mount://sote/music/track{Track:D2}.vsnd" );
		if ( file == null || !file.IsValid ) return;
		handle = Sound.Play( new SoundEvent { Sounds = [file], UI = true } );
		if ( handle != null ) handle.ListenLocal = true;
	}

	protected override void OnDisabled()
	{
		handle?.Stop();
		handle = null;
	}
}
