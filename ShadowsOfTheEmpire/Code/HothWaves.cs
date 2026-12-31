using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

internal enum HothUnit
{
	Walker = 0x41544154, Scout = 0x41545354, Probe = 0x50524254, Speeder = 0x53706472
}

internal readonly record struct HothWake( HothUnit Unit, int Slot, Vector3 Position, Vector3 Angles,
	int Escort = -1, int Order = 0 );

internal sealed partial class LevelData
{
	// 471050 replaces even the player's authored pose after processing the wake list.
	// PC units and angles throughout. Wing offsets are in world axes.
	static (Vector3 Center, Vector3 Lead, float Yaw, float Pitch, float WingZ, float RearZ) Formation( int wave )
		=> wave switch
		{
			0 => (new(500,500,0), new(1250,1750,84), 137, 0, 114, 134),
			1 => (new(-1000,-250,0), new(-750,1150,114), -190, 0, 94, 134),
			2 => (new(0,-750,0), new(1000,0,100), 120, -20, 54, 94),
			3 => (new(-1250,-1000,0), new(-750,500,180), -190, -20, 94, 134),
			_ => throw new ArgumentOutOfRangeException( nameof(wave) )
		};

	internal sealed class HothWave( int index, HothWake[] entries )
	{
		internal int Index => index;
		internal Vector3 Center => Formation( index ).Center;
		internal const float Radius = 1300;
		internal ReadOnlySpan<HothWake> Entries => entries;
	}

	internal HothWave[] ReadHothWaves()
	{
		var groups = ReadGroups();
		var ships = groups.Find( g => g.Type == (int)HothUnit.Speeder );
		Require( ships.Count == 4 && ships.Stride == 604 );
		int player = objectOrigin + ships.Offset;
		for ( int i = 0; i < ships.Count; i++ )
			Require( Big( player + ships.Stride * i + 108 ) == (i == 0 ? 1 : 0) );

		// Relative links address the second word, including for raw vectors and signed pairs.
		int Link( int field, int bytes ) => Payload( Big( field ), bytes - 4 ) - 4;
		int table = Link( player + 532, 20 );
		Require( Big( table + 16 ) == 0 );
		var waves = new HothWave[4];
		for ( int w = 0; w < waves.Length; w++ )
		{
			var f = Formation( w );
			var entries = new List<HothWake>( 14 );
			entries.Add( new( HothUnit.Speeder, 0, f.Lead, new( f.Yaw, f.Pitch, 0 ) ) );
			int p = Link( table + w * 4, 12 );
			int seen = 0;
			for ( ; ; p += 12 )
			{
				Require( p <= BlockEnd - 4 );
				if ( Big( p ) == 0 ) break;
				Require( p <= BlockEnd - 12 );
				var unit = (HothUnit)Big( p );
				int count = Big( p + 4 );
				int bit = unit switch
				{
					HothUnit.Speeder => 1, HothUnit.Probe => 2,
					HothUnit.Scout => 4, HothUnit.Walker => 8, _ => 0
				};
				Require( bit != 0 && (seen & bit) == 0 );
				seen |= bit;
				var group = groups.Find( g => g.Type == (int)unit );
				int limit = unit == HothUnit.Walker ? 2 : 4;
				bool wing = unit == HothUnit.Speeder;
				int expected = unit switch
				{
					HothUnit.Speeder => 3,
					HothUnit.Probe => w is 0 or 3 ? 4 : 2,
					HothUnit.Scout => w == 3 ? 4 : 2,
					_ => w - 1
				};
				Require( group.Count == limit && count == expected && count > 0 );
				int stride = wing ? 4 : 24;
				int args = Link( p + 8, count * stride );
				for ( int i = 0; i < count; i++, args += stride )
				{
					if ( wing )
					{
						int pair = Big( args );
						Require( (pair >> 16) is 0 or 7 or 44 or 50 && unchecked((short)pair) is >= -1 and <= 1 );
						var at = new Vector3( f.Lead.x + (i == 0 ? -80 : i == 1 ? 80 : -20),
							f.Lead.y + 40, i == 2 ? f.RearZ : f.WingZ );
						entries.Add( new( unit, i + 1, at, new( f.Yaw, 0, 0 ), unchecked((short)pair), pair >> 16 ) );
					}
					else
					{
						int escort = unit == HothUnit.Scout && w != 1 ? i / 2 : -1;
						entries.Add( new( unit, i, Position( args, true ), Position( args + 12, true ), escort ) );
					}
				}
			}
			Require( seen == (w == 0 ? 3 : w == 1 ? 7 : 15) );
			waves[w] = new HothWave( w, entries.ToArray() );
		}
		return waves;
	}

	internal RivalData.Node[] ReadWingPath()
	{
		int start = Payload( Big( objectOrigin + 20 ), 72*84-4 ) - 4;
		var nodes = new RivalData.Node[72];
		for ( int i = 0; i < nodes.Length; i++ )
		{
			int p = start + i*84;
			int count = Big( p );
			Require( count == (i == 53 ? 3 : i == 10 ? 2 : 1) );
			for ( int n = 0; n < count; n++ ) Require( (uint)Big( p + 8 + 4*n ) < nodes.Length );
			nodes[i] = new( Position( p + 56, true ), Position( p + 68, true ), count,
				Big( p + 8 ), Big( p + 12 ), Big( p + 16 ) );
		}
		return nodes;
	}
}
