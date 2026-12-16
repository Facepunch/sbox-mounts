// Ported from thesupersupersigma/rustyAC crates/rustyac-content (acd.rs), Copyright (c) 2026 thesupersupersigma.
// SPDX-License-Identifier: MIT OR Apache-2.0
//
// A car's packed data, `content/cars/<car>/data.acd`, read the way the game reads it:
// decrypted in memory, never written anywhere. The key comes from the car folder's
// name (`ksSecurity::keyFromString`); entries are name (i32 length + bytes), size i32,
// then size i32 words of which only the low byte counts minus the repeating key.

#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace AssettoCorsa;

public sealed class Acd
{
	public Dictionary<string, byte[]> Files { get; } = new( StringComparer.OrdinalIgnoreCase );

	const int Magic = -1111;

	/// <summary>`ksSecurity::keyFromString`: eight numbers 0..255 from the folder name.
	/// Null when a name would make the game divide by zero.</summary>
	public static string KeyFromString( string name )
	{
		var c = new int[name.Length];
		for ( int i = 0; i < name.Length; i++ )
			c[i] = (sbyte)(byte)name[i];
		var n = c.Length;
		bool Div( int a, int b, out int r ) { r = b == 0 ? 0 : a / b; return b != 0; }
		bool Rem( int a, int b, out int r ) { r = b == 0 ? 0 : a - a / b * b; return b != 0; }

		unchecked
		{
			var k1 = 0;
			foreach ( var ch in c ) k1 += ch;

			var k2 = 0;
			for ( var i = 0; i < n - 1; i += 2 )
				k2 = k2 * c[i] - c[i + 1];

			var k3 = 0;
			for ( var i = 1; i < n - 3; i += 3 )
			{
				k3 *= c[i];
				if ( !Div( k3, c[i + 1] + 0x1b, out var d ) ) return null;
				k3 = d + (-0x1b - c[i - 1]);
			}

			var k4 = 0x1683;
			for ( var i = 1; i < n; i++ ) k4 -= c[i];

			var k5 = 0x42;
			for ( var i = 1; i < n - 4; i += 4 )
			{
				k5 = (c[i] + 0xf) * k5;
				k5 = (c[i - 1] + 0xf) * k5 + 0x16;
			}

			var k6 = 0x65;
			for ( var i = 0; i < n - 2; i += 2 ) k6 -= c[i];

			var k7 = 0xab;
			for ( var i = 0; i < n - 2; i += 2 )
			{
				if ( !Rem( k7, c[i], out var r ) ) return null;
				k7 = r;
			}

			var k8 = 0xab;
			for ( var i = 0; i < n - 1; i++ )
			{
				if ( !Div( k8, c[i], out var d ) ) return null;
				k8 = d + c[i + 1];
			}

			return string.Join( "-", new[] { k1, k2, k3, k4, k5, k6, k7, k8 }.Select( k => (k & 0xff).ToString() ) );
		}
	}

	/// <summary>Decrypts a container. Throws <see cref="InvalidDataException"/> when the
	/// container is cut short or is not a data.acd.</summary>
	public static Acd Decrypt( byte[] container, string key )
	{
		var keyBytes = Encoding.ASCII.GetBytes( key ?? "" );
		if ( keyBytes.Length == 0 ) throw new InvalidDataException( "empty key" );

		int I32( int pos ) => BitConverter.ToInt32( container, pos );

		var pos = 0;
		if ( container.Length >= 4 && I32( 0 ) == Magic )
		{
			// a DLC's key follows (read and kept, never refused — see Kn5 DLC note)
			pos = 8;
		}
		if ( pos > container.Length ) throw new InvalidDataException( "the container is cut short" );

		var acd = new Acd();
		while ( pos + 4 <= container.Length )
		{
			var start = pos;
			InvalidDataException Broken() => new( $"the container is cut short or is not a data.acd (entry at byte {start})" );

			var nameLen = I32( pos ); pos += 4;
			if ( nameLen < 0 || pos + nameLen > container.Length ) throw Broken();
			var name = Encoding.UTF8.GetString( container, pos, nameLen ); pos += nameLen;
			if ( pos + 4 > container.Length ) throw Broken();
			long size = I32( pos ); pos += 4;
			if ( size < 0 || pos + size * 4 > container.Length ) throw Broken();

			var plain = new byte[size];
			for ( long i = 0; i < size; i++ )
				plain[i] = (byte)(container[pos + i * 4] - keyBytes[i % keyBytes.Length]);
			pos += (int)(size * 4);

			acd.Files[name] = plain;
		}
		return acd;
	}
}
