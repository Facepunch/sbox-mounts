using Sandbox;
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Buffers.Binary;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal sealed class GladiatorData
	{
		internal sealed class Clip( int frames )
		{
			internal readonly int Frames = frames;
			internal readonly Vector3[][] Angles = new Vector3[15][];
			internal readonly Vector3[][] Offsets = new Vector3[15][];
		}
		internal readonly Clip[] Clips = new Clip[7];
		internal readonly Vector3[] Nodes = new Vector3[52];
		internal readonly int[] Edges = new int[52 * 8];
	}

	internal GladiatorData BuildGladiator( GameObject world, EchoEncounter combat, PcMeshes meshes, string name, Stream executable, bool menu = false )
	{
		var groups = ReadGroups();
		var bosses = groups.Find( g => g.Type == 0x426f7373 );
		Require( bosses.Count == 1 && bosses.Stride == 1992 );
		int p = Payload( bosses.Offset, 1988 );
		int link = Big( p + 112 );
		var obj = Resolve( groups, link );
		Require( obj.Type == Dfob && obj.Index == 41 && Big( p + 116 ) == 0x676c6164 &&
			Big( p + 0x580 ) == 1 && Big( p + 0x584 ) == 0 && Big( p + 172 ) == 0x1000018 );
		var bank = new GladiatorData();
		var pictureBank = new PcPictures( executable );
		long saved = executable.Position;
		try
		{
			ReadGladiatorGraph( bank, executable );
			foreach ( var motion in Chains( 0, bosses.Offset, 0x8c ) )
				GladiatorClip( bank, motion, pictureBank );
			bank.Clips[6] = bank.Clips[2];
			for ( int i = 1; i <= 6; ++i ) Require( bank.Clips[i] != null );
		}
		finally { executable.Position = saved; }

		// CityActors has already resolved and built the PC model. Move its
		// root transform onto the sensing actor without duplicating geometry.
		var actor = menu ? world : world.Children.Single( x => x.Name == "City Boss 0 Dfob 41" );
		var body = actor.Children.Single();
		var named = new Dictionary<string, GameObject>();
		void Find( GameObject current )
		{
			if ( current.Name.StartsWith( "Node " ) ) named.Add( current.Name, current );
			foreach ( var child in current.Children ) Find( child );
		}
		Find( body );
		actor.LocalPosition = Position( p + 76, true ) * meshes.Units;
		actor.LocalRotation = Rotation.FromYaw( BitConverter.Int32BitsToSingle( Big( p + 16 ) ) );
		body.LocalPosition = Vector3.Zero;
		body.LocalRotation = Rotation.Identity;
		body.Enabled = menu;
		actor.Tags.Add( "npc" );
		actor.Tags.Add( "xizor" );
		actor.Tags.Add( "boss" );
		var ai = actor.AddComponent<PalaceGladiator>();
		ai.Standalone = menu;
		ai.Encounter = combat;
		ai.Body = body;
		ai.Joints = new GameObject[15];
		for ( int j = 0; j < ai.Joints.Length; ++j )
			ai.Joints[j] = named[$"Node {ReadRoot( 0x1000019 + j, default ).Node}"];
		// 455F1A–455FD6 hides the pelvis mesh and the torso's own mesh,
		// leaving the head subtree (child 2 of 33) enabled.
		ai.Pelvis = ai.Joints[1].Children.Single( c => c.Name.StartsWith( "Mesh " ) );
		ai.Torso = ai.Joints[8].Children.Single( c => c.Name.StartsWith( "Mesh " ) );
		ai.Zones = new GameObject[9];
		for ( int i = 0; i < 9; ++i )
		{
			int refId = Big( p + 0x510 + i * 4 );
			int q = Payload( refId, 128 );
			Require( Resolve( groups, refId ).Type == 0x45536864 && Big( q + 124 ) == bosses.Offset &&
				Big( p + 0x4dc + i * 4 ) == 0x42c80000 );
			float Value( int field ) => BitConverter.Int32BitsToSingle( Big( q + field ) );
			if ( Value( 92 ) <= 0 ) continue;
			var center = Position( q + 112, true );
			if ( i == 8 ) center = center.WithZ( 20 ); // 45A337
			var zone = ai.Zones[i] = new GameObject( false, $"Gladiator EShd {i}" ) { Parent = actor };
			zone.LocalPosition = center * meshes.Units;
			zone.Tags.Add( "boss" );
			if ( menu ) zone.Tags.Add( "gladiator_zone" );
			var sink = zone.AddComponent<PalaceGladiatorZone>();
			sink.Boss = ai;
			sink.Index = i;
			var hull = zone.AddComponent<HullCollider>( false );
			hull.Type = HullCollider.PrimitiveType.Cylinder;
			hull.Radius = Value( 92 ) * meshes.Units;
			hull.Height = (Value( 104 ) - Value( 100 )) * meshes.Units;
			hull.Center = Vector3.Up * ((Value( 104 ) + Value( 100 )) * .5f * meshes.Units);
			hull.Enabled = true;
		}
		return bank;
	}

	static void ReadGladiatorGraph( GladiatorData bank, Stream stream )
	{
		// The two tables are contiguous in the PC .data section.
		stream.Position = 0x6f15a8 - 0x401c00;
		using var reader = new BinaryReader( stream, System.Text.Encoding.UTF8, true );
		for ( int i = 0; i < 52; ++i )
		{
			var v = new Vector3( reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle() );
			Require( float.IsFinite( v.LengthSquared ) );
			bank.Nodes[i] = v;
		}
		int links = 0;
		for ( int i = 0; i < bank.Edges.Length; ++i )
		{
			int next = bank.Edges[i] = reader.ReadInt32();
			if ( next == 9999 ) continue;
			Require( (uint)next < 52 );
			++links;
		}
		Require( links == 110 && bank.Nodes[0] == new Vector3( 59, 23, 106 ) );
	}

	void GladiatorClip( GladiatorData bank, Motion motion, PcPictures pictures )
	{
		int row = motion.Tag switch
		{
			0x47574c4b => 1, 0x47445550 => 2, 0x4744574e => 3,
			0x47444945 => 4, 0x47525345 => 5, _ => throw new InvalidDataException()
		};
		int n = motion.Frames;
		Require( bank.Clips[row] == null && n == (row switch { 1 => 41, 4 => 80, 5 => 55, _ => 15 }) );
		var clip = bank.Clips[row] = new GladiatorData.Clip( n );
		int link = motion.FirstLink;
		for ( int i = 14; i >= 0; --i )
		{
			int at = Payload( link, 36 );
			int offset = Big( at - 4 );
			int d = Payload( offset, 116 );
			Require( Big( at + 4 ) == 0x1000019 + i && Big( d + 60 ) == 0x3f800000 );
			var track = new Track( i, offset, Big( d + 68 ), Big( d + 72 ), Big( d + 76 ) );
			// 406289 tests bit 2. Pointers in disabled channels are not data.
			bool translated = (Big( d - 4 ) & 0x20000) != 0;
			int end = offset - 40;
			for ( int axis = 2; axis >= 0; --axis )
			{
				if ( translated ) Series( Big( d + 92 + axis * 4 ) );
				Series( Big( d + 68 + axis * 4 ) );
			}
			void Series( int series )
			{
				if ( series == 0 || series == 0x090001fc ) return;
				end -= 4 * n;
				Require( series == end );
			}
			var rotation = clip.Angles[i] = new Vector3[n];
			var path = clip.Offsets[i] = new Vector3[n];
			var bind = Position( d + 48, true ) * PcMeshes.Scale;
			Vector3[] zero = translated && Big( d + 92 ) == 0x090001fc ? pictures.Heights( 0x090001fc, 0, n ) : null;
			float Axis( int field, int j ) => Big( d + field ) switch
			{
				0 => BitConverter.Int32BitsToSingle( Big( d + field + 12 ) ),
				0x090001fc => zero[j].z / PcMeshes.Scale,
				var series => Sample( motion, series, j )
			};
			for ( int j = 0; j < n; ++j )
			{
				rotation[j] = Keys( motion, track, j );
				path[j] = bind;
				if ( translated ) path[j] += new Vector3( Axis( 92, j ), Axis( 96, j ), Axis( 100, j ) ) * PcMeshes.Scale;
			}
			if ( path.All( v => v == bind ) ) clip.Offsets[i] = [bind];
			link = Big( at + 8 );
		}
		Require( link == 0 );
	}
}
