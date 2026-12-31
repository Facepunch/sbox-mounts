using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.CompilerServices;
using Sandbox.UI;

namespace Respawn.R5;

internal struct ApexRuiXfrm
{
	public Vector2 Org;
	public Vector2 GradX;
	public Vector2 GradY;

	public readonly Vector2 Eval( float u, float v ) => Org + GradX * u + GradY * v;

	public readonly Rect Bounds( Vector2 scale )
	{
		var o = Org * scale;
		var gx = GradX * scale;
		var gy = GradY * scale;
		var p0 = o;
		var p1 = o + gx;
		var p2 = o + gy;
		var p3 = o + gx + gy;
		var lo = Vector2.Min( Vector2.Min( p0, p1 ), Vector2.Min( p2, p3 ) );
		var hi = Vector2.Max( Vector2.Max( p0, p1 ), Vector2.Max( p2, p3 ) );
		return new Rect( lo, hi - lo );
	}
}

/// <summary>
/// Runtime instance of a real Apex Legends <c>ui</c> v43 RUI asset: holds its data block, per-transform
/// sizes, live evaluated transforms, loaded <c>uiia</c> image handles, formatted strings, and live weapon/HUD inputs.
/// Designed cleanly so both 3D weapon screens/optics and full-screen RUI HUD panels share it.
/// </summary>
internal sealed class ApexRuiState
{
	public readonly ApexRuiAsset Asset;
	public readonly byte[] Data;
	public readonly Vector4[] Sizes;
	internal ApexRuiXfrm[] Xfrms;
	internal Vector2 ActualRes;
	internal int LayoutBytePos;
	internal int NextXfrmIdx;
	public float Time;
	public float AdsFrac;
	public bool Hidden;
	public Vector4 ReticleColor = new( 1.0f, 0.14f, 0.08f, 1.0f );

	internal readonly List<(string Path, ulong Guid)> Images = [];
	internal readonly List<string> Strings = [];
	private readonly Dictionary<string, (int Offset, int Type)> _argMap = new( StringComparer.OrdinalIgnoreCase );

	public ApexRuiState( ApexRuiAsset asset, IEnumerable<string> declaredArgNames = null )
	{
		Asset = asset;
		Data = new byte[Math.Max( asset.DataSize + 64, asset.Defaults.Length + 64 )];
		asset.Defaults.CopyTo( Data, 0 );
		var tfCap = Math.Max( asset.Transforms.Length + 16, 16 );
		Sizes = new Vector4[tfCap];
		Xfrms = new ApexRuiXfrm[tfCap];
		ActualRes = asset.Size;

		// Seed static default text strings baked into ui v43 Defaults (e.g. Flatline "FULL"/"SEMI"/"Heavy", sniper range numbers).
		if ( asset.DefaultStrings is { Count: > 0 } )
		{
			foreach ( var (ofs, str) in asset.DefaultStrings )
			{
				if ( ofs + 8 > Data.Length ) continue;
				var idx = RegisterString( str );
				BinaryPrimitives.WriteInt64LittleEndian( Data.AsSpan( ofs ), ApexRuiVm.TagDataStr | (uint)idx );
			}
		}

		// Match WEPN Args names against ui v43 ArgSlots using exact NameOffset string-length deltas!
		if ( declaredArgNames is not null && asset.Args is { Length: > 0 } slots )
			BindArgNames( declaredArgNames.Append( "centerOffset" ), slots );
	}

	private void BindArgNames( IEnumerable<string> names, ApexRuiAsset.ArgSlot[] slots )
	{
		var unique = names.Distinct( StringComparer.OrdinalIgnoreCase ).ToList();
		// Primary path: exact native symbol-table hash lookup (zero ambiguity across same-length args).
		if ( Asset.RootSymTab.HashCount > 0 && Asset.VarHash is { Length: > 0 } )
		{
			foreach ( var n in unique )
			{
				if ( Asset.TryLookupVar( n, out var slot ) )
					_argMap[n] = (slot.Offset, slot.DataType);
			}
			return;
		}

		// Legacy fallback when symbol table metadata is absent: match by NameOffset length deltas + type.
		var used = new HashSet<string>( StringComparer.OrdinalIgnoreCase );
		for ( var i = 0; i < slots.Length; i++ )
		{
			var expectedLen = i + 1 < slots.Length ? slots[i + 1].NameOffset - slots[i].NameOffset - 1 : -1;
			string match = null;
			if ( expectedLen > 0 )
			{
				match = unique.FirstOrDefault( n => !used.Contains( n ) && n.Length == expectedLen && TypeMatches( n, slots[i].DataType ) )
					?? unique.FirstOrDefault( n => !used.Contains( n ) && n.Length == expectedLen );
			}
			else if ( i == slots.Length - 1 )
			{
				match = unique.FirstOrDefault( n => !used.Contains( n ) && TypeMatches( n, slots[i].DataType ) )
					?? unique.FirstOrDefault( n => !used.Contains( n ) );
			}
			if ( match is not null )
			{
				used.Add( match );
				_argMap[match] = (slots[i].Offset, slots[i].DataType);
			}
		}
		foreach ( var n in unique )
		{
			if ( _argMap.ContainsKey( n ) ) continue;
			for ( var i = 0; i < slots.Length; i++ )
			{
				if ( _argMap.Values.Any( v => v.Offset == slots[i].Offset ) ) continue;
				if ( TypeMatches( n, slots[i].DataType ) )
				{
					_argMap[n] = (slots[i].Offset, slots[i].DataType);
					break;
				}
			}
		}
	}

	private static bool TypeMatches( string name, int type )
	{
		var low = name.ToLowerInvariant();
		if ( type == 3 ) // bool
			return low.StartsWith( "is" ) || low.StartsWith( "has" ) || low.StartsWith( "show" ) || low.Contains( "cloaked" ) || low.Contains( "firing" ) || low.Contains( "reloading" ) || low.Contains( "cooling" ) || low.Contains( "amped" );
		if ( type == 4 ) // int
			return low.Contains( "ammo" ) && !low.Contains( "frac" ) || low.Contains( "clip" ) || low.Contains( "count" ) || low.Contains( "shots" ) || low.Contains( "type" ) || low.Contains( "mythic" ) || low.Contains( "index" ) || low.Contains( "mode" );
		if ( type == 5 ) // float
			return low == "vis" || low.Contains( "frac" ) || low.Contains( "fov" ) || low.Contains( "time" ) || low.Contains( "charge" ) || low.Contains( "charging" ) || low.Contains( "dist" ) || low.Contains( "spread" );
		if ( type == 6 ) // float2
			return low.Contains( "offset" ) || low.Contains( "pos" ) || low.Contains( "size" );
		if ( type == 7 ) // float3
			return low.Contains( "angle" ) || low.Contains( "dir" ) || low.Contains( "pos" ) || low.Contains( "vel" ) || low.Contains( "color" );
		if ( type == 8 ) // float4
			return low.Contains( "offset" ) || low.Contains( "color" ) || low.Contains( "rect" );
		if ( type == 9 ) // gameTime
			return low.Contains( "time" );
		return true;
	}

	private bool TryResolveArg( string name, out (int Offset, int Type) arg )
	{
		if ( _argMap.TryGetValue( name, out arg ) ) return true;
		if ( Asset.TryLookupVar( name, out var slot ) )
		{
			arg = (slot.Offset, slot.DataType);
			_argMap[name] = arg;
			return true;
		}
		return false;
	}

	[MethodImpl( MethodImplOptions.AggressiveInlining )]
	public byte B( int at ) => (uint)at < (uint)Data.Length ? Data[at] : (byte)0;
	[MethodImpl( MethodImplOptions.AggressiveInlining )]
	public float F( int at ) => (uint)(at + 4) <= (uint)Data.Length ? BinaryPrimitives.ReadSingleLittleEndian( Data.AsSpan( at ) ) : 0f;
	[MethodImpl( MethodImplOptions.AggressiveInlining )]
	public void F( int at, float v ) { if ( (uint)(at + 4) <= (uint)Data.Length ) BinaryPrimitives.WriteSingleLittleEndian( Data.AsSpan( at ), v ); }
	[MethodImpl( MethodImplOptions.AggressiveInlining )]
	public int I( int at ) => (uint)(at + 4) <= (uint)Data.Length ? BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( at ) ) : 0;
	[MethodImpl( MethodImplOptions.AggressiveInlining )]
	public void I( int at, int v ) { if ( (uint)(at + 4) <= (uint)Data.Length ) BinaryPrimitives.WriteInt32LittleEndian( Data.AsSpan( at ), v ); }

	public void Arg( string name, float value )
	{
		if ( !TryResolveArg( name, out var arg ) ) return;
		if ( arg.Type == 4 ) I( arg.Offset, (int)value );
		else if ( arg.Type == 3 ) I( arg.Offset, value != 0f ? 1 : 0 );
		else if ( arg.Type is 5 or 9 ) F( arg.Offset, value );
		else if ( arg.Type == 6 ) { F( arg.Offset, value ); F( arg.Offset + 4, 0f ); }
	}

	public void ArgVec2( string name, Vector2 v )
	{
		if ( !TryResolveArg( name, out var arg ) ) return;
		F( arg.Offset, v.x );
		F( arg.Offset + 4, v.y );
	}

	public void ArgVec3( string name, Vector3 v )
	{
		if ( !TryResolveArg( name, out var arg ) ) return;
		F( arg.Offset, v.x );
		F( arg.Offset + 4, v.y );
		F( arg.Offset + 8, v.z );
	}

	public void ArgVec4( string name, Vector4 v )
	{
		if ( !TryResolveArg( name, out var arg ) ) return;
		F( arg.Offset, v.x );
		F( arg.Offset + 4, v.y );
		F( arg.Offset + 8, v.z );
		F( arg.Offset + 12, v.w );
	}

	public void SetImg( int at, string path, ulong guid = 0 )
	{
		if ( string.IsNullOrEmpty( path ) && guid == 0 ) { I( at, 0 ); return; }
		var idx = RegisterImage( path, guid );
		I( at, idx );
	}

	public void SetStr( int at, string text )
	{
		var idx = RegisterString( text ?? "" );
		if ( (uint)(at + 8) <= (uint)Data.Length )
			BinaryPrimitives.WriteInt64LittleEndian( Data.AsSpan( at ), ApexRuiVm.TagDataStr | (uint)idx );
		else
			I( at, idx );
	}

	public void SetVec3( int at, Vector3 v ) { F( at, v.x ); F( at + 4, v.y ); F( at + 8, v.z ); }
	public void SetVec4( int at, Vector4 v ) { F( at, v.x ); F( at + 4, v.y ); F( at + 8, v.z ); F( at + 12, v.w ); }

	public int RegisterImage( string path, ulong guid )
	{
		for ( var i = 0; i < Images.Count; i++ )
			if ( (guid != 0 && Images[i].Guid == guid) || string.Equals( Images[i].Path, path, StringComparison.OrdinalIgnoreCase ) )
				return i + 1;
		Images.Add( (path ?? "", guid) );
		return Images.Count;
	}

	public (string Path, ulong Guid)? ImageAt( int dataOfs )
	{
		if ( (uint)(dataOfs + 8) <= (uint)Data.Length )
		{
			var raw64 = BinaryPrimitives.ReadInt64LittleEndian( Data.AsSpan( dataOfs ) );
			if ( (raw64 >> 32) == 8 )
			{
				var sIdx = (int)(raw64 & 0xFFFFFFFF);
				if ( sIdx > 0 && sIdx <= Strings.Count && !string.IsNullOrEmpty( Strings[sIdx - 1] ) )
					return (Strings[sIdx - 1], 0UL);
				return null;
			}
		}
		var idx = I( dataOfs );
		return idx > 0 && idx <= Images.Count ? Images[idx - 1] : null;
	}

	public int RegisterString( string text )
	{
		text = ApexRuiVm.LocalizeApexKey( text ?? "" );
		for ( var i = 0; i < Strings.Count; i++ )
			if ( Strings[i] == text )
				return i + 1;
		if ( Strings.Count > 128 ) Strings.RemoveRange( 0, 64 );
		Strings.Add( text );
		return Strings.Count;
	}

	public string TextAt( int dataOfs )
	{
		// Formatted string pointers stored as 64-bit tagged handles (0x700000000 + index) or low 32-bit index.
		var raw = I( dataOfs );
		if ( raw > 0 && raw <= Strings.Count ) return Strings[raw - 1];
		return "";
	}

	internal void ResetLayout( Vector2? actualRes = null )
	{
		if ( Xfrms is null || Xfrms.Length < Sizes.Length )
			Xfrms = new ApexRuiXfrm[Math.Max( Sizes.Length, 16 )];
		ActualRes = actualRes is { x: > 1f, y: > 1f } r ? r : Asset.Size;
		LayoutBytePos = 0;
		NextXfrmIdx = 3;

		var full = new ApexRuiXfrm
		{
			Org = Vector2.Zero,
			GradX = new Vector2( 1f, 0f ),
			GradY = new Vector2( 0f, 1f ),
		};
		Xfrms[0] = full;
		Xfrms[1] = full;
		Sizes[0] = new Vector4( ActualRes.x, ActualRes.x, ActualRes.y, ActualRes.y );
		Sizes[1] = Sizes[0];

		// Transform 2: aspect-preserving letterboxed canvas centered in [0..1]
		var sx = Asset.Size.x / MathF.Max( 1f, ActualRes.x );
		var sy = Asset.Size.y / MathF.Max( 1f, ActualRes.y );
		float gx, gy;
		if ( sx <= sy ) { gx = sy > 1e-5f ? sx / sy : 1f; gy = 1f; }
		else { gy = sx > 1e-5f ? sy / sx : 1f; gx = 1f; }
		Xfrms[2] = new ApexRuiXfrm
		{
			Org = new Vector2( 0.5f - gx * 0.5f, 0.5f - gy * 0.5f ),
			GradX = new Vector2( gx, 0f ),
			GradY = new Vector2( 0f, gy ),
		};
		Sizes[2] = new Vector4( ActualRes.x * gx, ActualRes.x * gx, ActualRes.y * gy, ActualRes.y * gy );
	}

	internal Vector2 GetGroupSize( int xfrmBegin, int xfrmEnd, int descXfrmBegin )
	{
		var begin = Math.Clamp( xfrmBegin, 0, Xfrms.Length );
		var end = Math.Clamp( xfrmEnd, begin, Xfrms.Length );
		if ( begin >= end ) return Vector2.Zero;

		var lo = new Vector2( float.MaxValue, float.MaxValue );
		var hi = new Vector2( -float.MaxValue, -float.MaxValue );
		for ( var i = begin; i < end; i++ )
		{
			var xf = Xfrms[i];
			var cLo = xf.Org + Vector2.Min( xf.GradX, Vector2.Zero ) + Vector2.Min( xf.GradY, Vector2.Zero );
			var cHi = xf.Org + Vector2.Max( xf.GradX, Vector2.Zero ) + Vector2.Max( xf.GradY, Vector2.Zero );
			lo = Vector2.Min( lo, cLo );
			hi = Vector2.Max( hi, cHi );
		}

		var descBegin = Math.Clamp( descXfrmBegin, 0, end );
		for ( var i = descBegin; i < end; i++ )
			Xfrms[i].Org -= lo;

		var sz = hi - lo;
		return new Vector2( MathF.Max( 0f, sz.x ), MathF.Max( 0f, sz.y ) );
	}

	internal void ApplyLayout( int endOfs, bool autoSize )
	{
		var bytes = Asset.TransformOpBytes;
		if ( bytes is null || bytes.Length == 0 ) return;
		var targetEnd = Math.Min( endOfs, bytes.Length );
		if ( LayoutBytePos >= targetEnd ) return;

		var workRes = autoSize ? Vector2.One : ActualRes;
		var rcpWorkRes = new Vector2( 1f / MathF.Max( 1e-5f, workRes.x ), 1f / MathF.Max( 1e-5f, workRes.y ) );

		Vector2 ReadSize( int idx )
		{
			var sz = (uint)idx < (uint)Sizes.Length ? new Vector2( Sizes[idx].x, Sizes[idx].z ) : Vector2.Zero;
			if ( sz.x <= 0.001f && sz.y <= 0.001f && Asset.Size.x < 1200f && idx == 3 )
				sz = Asset.Size;
			return sz;
		}

		ApexRuiXfrm GetXfrm( int idx ) => (uint)idx < (uint)Xfrms.Length ? Xfrms[idx] : Xfrms[0];
		ushort U16( int pos ) => BinaryPrimitives.ReadUInt16LittleEndian( bytes.AsSpan( pos ) );

		while ( LayoutBytePos < targetEnd )
		{
			int op = bytes[LayoutBytePos++];
			if ( op == 0x00 ) // ZeroPin_AutoSize: single transform in pixel units
			{
				if ( NextXfrmIdx < Xfrms.Length )
				{
					var idx = NextXfrmIdx++;
					var sz = ReadSize( idx );
					Xfrms[idx] = new ApexRuiXfrm
					{
						Org = Vector2.Zero,
						GradX = new Vector2( sz.x, 0f ),
						GradY = new Vector2( 0f, sz.y ),
					};
				}
				continue;
			}

			if ( LayoutBytePos >= targetEnd ) break;
			int count = bytes[LayoutBytePos++];
			int words = op switch
			{
				0x01 => 1,
				>= 0x02 and <= 0x07 => 6,
				>= 0x08 and <= 0x0A => 11,
				0x0B => 16,
				0x0C => 4,
				0x0D => 3,
				_ => -1,
			};
			if ( words < 0 || count == 0 || LayoutBytePos + count * words * 2 > bytes.Length )
			{
				LayoutBytePos = targetEnd;
				break;
			}

			for ( var c = 0; c < count; c++, LayoutBytePos += words * 2 )
			{
				var p = LayoutBytePos;
				if ( op == 0x0C ) // Rotate in-place (aspect-correct in workingRes pixel space)
				{
					var ti = U16( p );
					if ( ti >= Xfrms.Length ) continue;
					ref var xf = ref Xfrms[ti];
					var turns = F( U16( p + 2 ) );
					if ( !float.IsFinite( turns ) ) continue;
					var ang = (turns - MathF.Truncate( turns )) * MathF.Tau;
					var (sn, cs) = MathF.SinCos( ang );
					var gx = xf.GradX;
					var gy = xf.GradY;
					var gxPx = gx * workRes;
					var gyPx = gy * workRes;
					var ngx = new Vector2( cs * gxPx.x - sn * gxPx.y, sn * gxPx.x + cs * gxPx.y ) * rcpWorkRes;
					var ngy = new Vector2( cs * gyPx.x - sn * gyPx.y, sn * gyPx.x + cs * gyPx.y ) * rcpWorkRes;
					var pivX = F( U16( p + 4 ) );
					var pivY = F( U16( p + 6 ) );
					xf.Org += (gx - ngx) * pivX + (gy - ngy) * pivY;
					xf.GradX = ngx;
					xf.GradY = ngy;
					continue;
				}

				if ( op == 0x0D ) // FinishAutoSize: affine-map [first..end-1] from local pixel space into target frame
				{
					var ti = U16( p );
					if ( ti >= Xfrms.Length ) continue;
					var tgt = Xfrms[ti];
					var tgtSz = ReadSize( ti );
					var first = U16( p + 2 );
					var end = Math.Min( (int)U16( p + 4 ), Xfrms.Length );
					var invW = tgtSz.x > 1e-6f ? 1f / tgtSz.x : 0f;
					var invH = tgtSz.y > 1e-6f ? 1f / tgtSz.y : 0f;
					var mx = tgt.GradX * invW;
					var my = tgt.GradY * invH;
					for ( var i = first; i < end; i++ )
					{
						var ch = Xfrms[i];
						Xfrms[i] = new ApexRuiXfrm
						{
							Org = ch.Org.x * mx + ch.Org.y * my + tgt.Org,
							GradX = ch.GradX.x * mx + ch.GradX.y * my,
							GradY = ch.GradY.x * mx + ch.GradY.y * my,
						};
					}
					continue;
				}

				if ( NextXfrmIdx >= Xfrms.Length ) continue;
				var idx = NextXfrmIdx++;
				var sz = ReadSize( idx );

				switch ( op )
				{
					case 0x01: // HalfPin_Clone
						Xfrms[idx] = GetXfrm( U16( p ) );
						break;

					case 0x02: // OnePin_PosOnly
					{
						var par = GetXfrm( U16( p ) );
						var gx = new Vector2( sz.x * rcpWorkRes.x, 0f );
						var gy = new Vector2( 0f, sz.y * rcpWorkRes.y );
						var anchor = par.Eval( F( U16( p + 2 ) ), F( U16( p + 4 ) ) );
						Xfrms[idx] = new ApexRuiXfrm
						{
							Org = anchor - gx * F( U16( p + 6 ) ) - gy * F( U16( p + 8 ) ),
							GradX = gx,
							GradY = gy,
						};
						break;
					}

					case 0x03: // OnePin_CopyScale
					{
						var par = GetXfrm( U16( p ) );
						var gx = new Vector2( par.GradX.Length, 0f );
						var gy = new Vector2( 0f, par.GradY.Length );
						var anchor = par.Eval( F( U16( p + 2 ) ), F( U16( p + 4 ) ) );
						Xfrms[idx] = new ApexRuiXfrm
						{
							Org = anchor - gx * F( U16( p + 6 ) ) - gy * F( U16( p + 8 ) ),
							GradX = gx,
							GradY = gy,
						};
						break;
					}

					case 0x04: // OnePin_Rigid
					{
						var parIdx = U16( p );
						var par = GetXfrm( parIdx );
						var parSz = ReadSize( parIdx );
						var gx = parSz.x > 1e-5f ? par.GradX * (sz.x / parSz.x) : Vector2.Zero;
						var gy = parSz.y > 1e-5f ? par.GradY * (sz.y / parSz.y) : Vector2.Zero;
						var anchor = par.Eval( F( U16( p + 2 ) ), F( U16( p + 4 ) ) );
						Xfrms[idx] = new ApexRuiXfrm
						{
							Org = anchor - gx * F( U16( p + 6 ) ) - gy * F( U16( p + 8 ) ),
							GradX = gx,
							GradY = gy,
						};
						break;
					}

					case 0x05: // OnePin_RigidCopyX
					case 0x06: // OnePin_RigidCopyY
					case 0x07: // OnePin_RigidLetterbox
					{
						var parIdx = U16( p );
						var par = GetXfrm( parIdx );
						var parSz = ReadSize( parIdx );
						var pGxPx = par.GradX * workRes;
						var pGyPx = par.GradY * workRes;
						var scaleX = parSz.x > 1e-5f ? pGxPx.Length / parSz.x : 1f;
						var scaleY = parSz.y > 1e-5f ? pGyPx.Length / parSz.y : 1f;
						var useY = op == 0x06 || (op == 0x07 && scaleY < scaleX);
						Vector2 uX, uY;
						if ( !useY )
						{
							uX = parSz.x > 1e-5f ? pGxPx / parSz.x : new Vector2( 1f, 0f );
							uY = new Vector2( -uX.y, uX.x );
						}
						else
						{
							uY = parSz.y > 1e-5f ? pGyPx / parSz.y : new Vector2( 0f, 1f );
							uX = new Vector2( uY.y, -uY.x );
						}
						var gx = (uX * sz.x) * rcpWorkRes;
						var gy = (uY * sz.y) * rcpWorkRes;
						var anchor = par.Eval( F( U16( p + 2 ) ), F( U16( p + 4 ) ) );
						Xfrms[idx] = new ApexRuiXfrm
						{
							Org = anchor - gx * F( U16( p + 6 ) ) - gy * F( U16( p + 8 ) ),
							GradX = gx,
							GradY = gy,
						};
						break;
					}

					case 0x08: // TwoPin_Scale
					{
						var p0 = GetXfrm( U16( p ) ).Eval( F( U16( p + 2 ) ), F( U16( p + 4 ) ) );
						var p1 = GetXfrm( U16( p + 6 ) ).Eval( F( U16( p + 8 ) ), F( U16( p + 10 ) ) );
						var invDu = F( U16( p + 16 ) );
						var invDv = F( U16( p + 18 ) );
						var gx = new Vector2( (p1.x - p0.x) * invDu, 0f );
						var gy = new Vector2( 0f, (p1.y - p0.y) * invDv );
						Xfrms[idx] = new ApexRuiXfrm
						{
							Org = p0 - gx * F( U16( p + 12 ) ) - gy * F( U16( p + 14 ) ),
							GradX = gx,
							GradY = gy,
						};
						if ( idx < Sizes.Length )
						{
							var sw = MathF.Abs( gx.x ) * workRes.x;
							var sh = MathF.Abs( gy.y ) * workRes.y;
							Sizes[idx] = new Vector4( sw, sw, sh, sh );
						}
						break;
					}

					case 0x09: // TwoPin_Pinch
					case 0x0A: // TwoPin_Stretch
					{
						var p0 = GetXfrm( U16( p ) ).Eval( F( U16( p + 2 ) ), F( U16( p + 4 ) ) );
						var p1 = GetXfrm( U16( p + 6 ) ).Eval( F( U16( p + 8 ) ), F( U16( p + 10 ) ) );
						var ds = new Vector2( F( U16( p + 16 ) ) * sz.x, F( U16( p + 18 ) ) * sz.y );
						var d = (p1 - p0) * workRes;
						var dsLenSq = MathF.Max( 1e-6f, ds.LengthSquared );
						var cCos = (d.x * ds.x + d.y * ds.y) / dsLenSq;
						var sSin = (d.y * ds.x - d.x * ds.y) / dsLenSq;
						var invPerp = op == 0x0A && d.Length > 1e-5f ? MathF.Sqrt( dsLenSq ) / d.Length : 1f;
						var gx = new Vector2( cCos * sz.x, sSin * invPerp * sz.x ) * rcpWorkRes;
						var gy = new Vector2( -sSin * invPerp * sz.y, cCos * sz.y ) * rcpWorkRes;
						Xfrms[idx] = new ApexRuiXfrm
						{
							Org = p0 - gx * F( U16( p + 12 ) ) - gy * F( U16( p + 14 ) ),
							GradX = gx,
							GradY = gy,
						};
						break;
					}

					case 0x0B: // ThreePin
					{
						var p0 = GetXfrm( U16( p ) ).Eval( F( U16( p + 2 ) ), F( U16( p + 4 ) ) );
						var p1 = GetXfrm( U16( p + 6 ) ).Eval( F( U16( p + 8 ) ), F( U16( p + 10 ) ) );
						var p2 = GetXfrm( U16( p + 12 ) ).Eval( F( U16( p + 14 ) ), F( U16( p + 16 ) ) );
						var d1 = p1 - p0;
						var d2 = p2 - p0;
						var c2y = F( U16( p + 22 ) );
						var c2x = F( U16( p + 24 ) );
						var c1y = F( U16( p + 26 ) );
						var c1x = F( U16( p + 28 ) );
						var gx = d1 * c1x + d2 * c2x;
						var gy = d1 * c1y + d2 * c2y;
						Xfrms[idx] = new ApexRuiXfrm
						{
							Org = p0 - gx * F( U16( p + 18 ) ) - gy * F( U16( p + 20 ) ),
							GradX = gx,
							GradY = gy,
						};
						break;
					}

					default:
						Xfrms[idx] = Xfrms[0];
						break;
				}
			}
		}
	}
}

/// <summary>128-bit SIMD register (4 x float32 / int32) for pure safe managed C# execution of lifted Apex RUI code.</summary>
internal struct Xmm
{
	public float X, Y, Z, W;
	public Xmm( float x, float y = 0, float z = 0, float w = 0 ) { X = x; Y = y; Z = z; W = w; }
	public uint UX { readonly get => BitConverter.SingleToUInt32Bits( X ); set => X = BitConverter.UInt32BitsToSingle( value ); }
	public uint UY { readonly get => BitConverter.SingleToUInt32Bits( Y ); set => Y = BitConverter.UInt32BitsToSingle( value ); }
	public uint UZ { readonly get => BitConverter.SingleToUInt32Bits( Z ); set => Z = BitConverter.UInt32BitsToSingle( value ); }
	public uint UW { readonly get => BitConverter.SingleToUInt32Bits( W ); set => W = BitConverter.UInt32BitsToSingle( value ); }
	public int IX { readonly get => BitConverter.SingleToInt32Bits( X ); set => X = BitConverter.Int32BitsToSingle( value ); }
	public int IY { readonly get => BitConverter.SingleToInt32Bits( Y ); set => Y = BitConverter.Int32BitsToSingle( value ); }
	public int IZ { readonly get => BitConverter.SingleToInt32Bits( Z ); set => Z = BitConverter.Int32BitsToSingle( value ); }
	public int IW { readonly get => BitConverter.SingleToInt32Bits( W ); set => W = BitConverter.Int32BitsToSingle( value ); }

	public readonly float Lane( int i ) => i switch { 0 => X, 1 => Y, 2 => Z, _ => W };
	public static Xmm FromU32( uint x, uint y = 0, uint z = 0, uint w = 0 ) => new(
		BitConverter.UInt32BitsToSingle( x ), BitConverter.UInt32BitsToSingle( y ),
		BitConverter.UInt32BitsToSingle( z ), BitConverter.UInt32BitsToSingle( w ) );
}

/// <summary>
/// Pure safe managed C# execution context for Apex Legends RUI update routines.
/// Uses tagged 64-bit addresses (no unsafe code, no pointers, no P/Invoke) and implements all 18 Apex RUI vtable callbacks.
/// </summary>
internal sealed class ApexRuiVm
{
	public const long TagVtable = 1L << 32;
	public const long TagFrame = 2L << 32;
	public const long TagInst = 3L << 32;
	public const long TagData = 4L << 32;
	public const long TagSizes = 5L << 32;
	public const long TagStack = 6L << 32;
	public const long TagStr = 7L << 32;
	public const long TagDataStr = 8L << 32;

	public ApexRuiState State;
	public long Rax, Rbx, Rcx, Rdx, Rsi, Rdi, Rbp, Rsp, R8, R9, R10, R11, R12, R13, R14, R15;
	public Xmm Xmm0, Xmm1, Xmm2, Xmm3, Xmm4, Xmm5, Xmm6, Xmm7, Xmm8, Xmm9, Xmm10, Xmm11, Xmm12, Xmm13, Xmm14, Xmm15;
	public bool ZF, CF, SF, OF, PF;

	private readonly byte[] _stack = new byte[8192];
	private readonly List<string> _litStrings = [];

	public void Reset( ApexRuiState state, Vector2? actualRes = null )
	{
		State = state;
		State.Hidden = false;
		State.ResetLayout( actualRes );
		Array.Clear( _stack );
		_litStrings.Clear();
		Rax = Rbx = Rsi = Rdi = Rbp = R10 = R11 = R12 = R13 = R14 = R15 = 0;
		Rcx = TagVtable;
		Rdx = TagFrame;
		R8 = TagInst;
		R9 = TagData;
		Rsp = TagStack + 6144;
		Xmm0 = Xmm1 = Xmm2 = Xmm3 = Xmm4 = Xmm5 = Xmm6 = Xmm7 = default;
		Xmm8 = Xmm9 = Xmm10 = Xmm11 = Xmm12 = Xmm13 = Xmm14 = Xmm15 = default;
		ZF = CF = SF = OF = PF = false;
	}

	public long Str( string s )
	{
		_litStrings.Add( s ?? "" );
		return TagStr | (uint)_litStrings.Count;
	}

	public string ResolveStr( long handle )
	{
		var tag = handle >> 32;
		var idx = (int)(handle & 0xFFFFFFFF);
		if ( tag == 7 && idx > 0 && idx <= _litStrings.Count ) return _litStrings[idx - 1];
		if ( (tag == 8 || tag == 0) && idx > 0 && idx <= State.Strings.Count ) return State.Strings[idx - 1];
		return "";
	}

	public byte LoadU8( long addr )
	{
		var tag = addr >> 32;
		var ofs = (int)(addr & 0xFFFFFFFF);
		if ( tag == 7 || tag == 8 )
		{
			var s = ResolveStr( addr );
			return s.Length > 0 ? (byte)s[0] : (byte)0;
		}
		if ( tag == 4 ) return (uint)ofs < (uint)State.Data.Length ? State.Data[ofs] : (byte)0;
		if ( tag == 6 ) return (uint)ofs < (uint)_stack.Length ? _stack[ofs] : (byte)0;
		if ( tag == 0 && ofs > 0 && ofs <= State.Strings.Count )
		{
			var s = State.Strings[ofs - 1];
			return s.Length > 0 ? (byte)s[0] : (byte)0;
		}
		return 0;
	}

	public void StoreU8( long addr, byte v )
	{
		var tag = addr >> 32;
		var ofs = (int)(addr & 0xFFFFFFFF);
		if ( tag == 4 ) { if ( (uint)ofs < (uint)State.Data.Length ) State.Data[ofs] = v; }
		else if ( tag == 6 ) { if ( (uint)ofs < (uint)_stack.Length ) _stack[ofs] = v; }
	}

	// ---- Memory reads/writes across tagged regions ----
	public int LoadI32( long addr )
	{
		var tag = addr >> 32;
		var ofs = (int)(addr & 0xFFFFFFFF);
		if ( tag == 4 ) return (uint)(ofs + 4) <= (uint)State.Data.Length ? BinaryPrimitives.ReadInt32LittleEndian( State.Data.AsSpan( ofs ) ) : 0;
		if ( tag == 6 ) return (uint)(ofs + 4) <= (uint)_stack.Length ? BinaryPrimitives.ReadInt32LittleEndian( _stack.AsSpan( ofs ) ) : 0;
		if ( tag == 5 )
		{
			var ti = ofs >> 4;
			if ( (uint)ti < (uint)State.Sizes.Length )
			{
				var s4 = State.Sizes[ti];
				var lane = (ofs >> 2) & 3;
				return BitConverter.SingleToInt32Bits( lane switch { 0 => s4.x, 1 => s4.y, 2 => s4.z, _ => s4.w } );
			}
			return 0;
		}
		if ( tag == 2 ) // FrameCtx
		{
			return ofs switch
			{
				0x98 => BitConverter.SingleToInt32Bits( State.Time ),
				0xAC => 1, // active / visible
				0xC0 => BitConverter.SingleToInt32Bits( State.AdsFrac ), // ADS zoom fraction (0 = hipfire HUD visible, 1 = scoped)
				0x10C => 0, // standard PC font sizing (0 = 24/28px, 1 = large accessibility font)
				_ => 0,
			};
		}
		return 0;
	}

	public long LoadI64( long addr )
	{
		var tag = addr >> 32;
		var ofs = (int)(addr & 0xFFFFFFFF);
		if ( tag == 6 ) return (uint)(ofs + 8) <= (uint)_stack.Length ? BinaryPrimitives.ReadInt64LittleEndian( _stack.AsSpan( ofs ) ) : 0;
		if ( tag == 4 ) return (uint)(ofs + 8) <= (uint)State.Data.Length ? BinaryPrimitives.ReadInt64LittleEndian( State.Data.AsSpan( ofs ) ) : 0;
		return LoadI32( addr );
	}

	public float LoadF32( long addr ) => BitConverter.Int32BitsToSingle( LoadI32( addr ) );

	public Xmm LoadXmm( long addr ) => new( LoadF32( addr ), LoadF32( addr + 4 ), LoadF32( addr + 8 ), LoadF32( addr + 12 ) );

	public void StoreI32( long addr, int v )
	{
		var tag = addr >> 32;
		var ofs = (int)(addr & 0xFFFFFFFF);
		if ( tag == 4 ) { if ( (uint)(ofs + 4) <= (uint)State.Data.Length ) BinaryPrimitives.WriteInt32LittleEndian( State.Data.AsSpan( ofs ), v ); }
		else if ( tag == 6 ) { if ( (uint)(ofs + 4) <= (uint)_stack.Length ) BinaryPrimitives.WriteInt32LittleEndian( _stack.AsSpan( ofs ), v ); }
		else if ( tag == 5 )
		{
			var ti = ofs >> 4;
			if ( (uint)ti < (uint)State.Sizes.Length )
			{
				var f = BitConverter.Int32BitsToSingle( v );
				var cur = State.Sizes[ti];
				var lane = (ofs >> 2) & 3;
				State.Sizes[ti] = lane switch
				{
					0 => new Vector4( f, cur.y, cur.z, cur.w ),
					1 => new Vector4( cur.x, f, cur.z, cur.w ),
					2 => new Vector4( cur.x, cur.y, f, cur.w ),
					_ => new Vector4( cur.x, cur.y, cur.z, f ),
				};
			}
		}
	}

	public void StoreI64( long addr, long v )
	{
		var tag = addr >> 32;
		var ofs = (int)(addr & 0xFFFFFFFF);
		if ( tag == 6 ) { if ( (uint)(ofs + 8) <= (uint)_stack.Length ) BinaryPrimitives.WriteInt64LittleEndian( _stack.AsSpan( ofs ), v ); }
		else if ( tag == 4 )
		{
			// String handles stored as 64-bit pointer into Data: store tagged TagDataStr | index so both
			// TextAt(ofs) (reads low 32 bits) and `cmp byte ptr [rax], 0` (checks first char via LoadU8) work!
			if ( (v >> 32) == 7 )
			{
				var str = ResolveStr( v );
				var idx = State.RegisterString( str );
				v = TagDataStr | (uint)idx;
			}
			if ( (uint)(ofs + 8) <= (uint)State.Data.Length ) BinaryPrimitives.WriteInt64LittleEndian( State.Data.AsSpan( ofs ), v );
			else StoreI32( addr, (int)v );
		}
		else StoreI32( addr, (int)v );
	}

	public void StoreF32( long addr, float v ) => StoreI32( addr, BitConverter.SingleToInt32Bits( v ) );

	public void StoreXmm( long addr, Xmm v )
	{
		StoreF32( addr, v.X );
		StoreF32( addr + 4, v.Y );
		StoreF32( addr + 8, v.Z );
		StoreF32( addr + 12, v.W );
	}

	public void Push( long v ) { Rsp -= 8; StoreI64( Rsp, v ); }
	public long Pop() { var v = LoadI64( Rsp ); Rsp += 8; return v; }

	// ---- Flags & comparisons ----
	public void CmpI( long a, long b )
	{
		var r = a - b;
		ZF = r == 0;
		SF = r < 0;
		CF = (ulong)a < (ulong)b;
		OF = ((a ^ b) & (a ^ r)) < 0;
		PF = false;
	}

	public void CmpI32( int a, int b )
	{
		var r = a - b;
		ZF = r == 0;
		SF = r < 0;
		CF = (uint)a < (uint)b;
		OF = ((a ^ b) & (a ^ r)) < 0;
		PF = false;
	}

	public void TestI( long a, long b )
	{
		var r = a & b;
		ZF = r == 0;
		SF = r < 0;
		CF = OF = PF = false;
	}

	public void Comiss( float a, float b )
	{
		if ( float.IsNaN( a ) || float.IsNaN( b ) ) { ZF = PF = CF = true; SF = OF = false; return; }
		ZF = a == b;
		CF = a < b;
		PF = SF = OF = false;
	}

	public bool Je => ZF;
	public bool Jne => !ZF;
	public bool Ja => !CF && !ZF;
	public bool Jae => !CF;
	public bool Jb => CF;
	public bool Jbe => CF || ZF;
	public bool Jg => !ZF && SF == OF;
	public bool Jge => SF == OF;
	public bool Jl => SF != OF;
	public bool Jle => ZF || SF != OF;
	public bool Jns => !SF;
	public bool Js => SF;
	public bool Jp => PF;

	// ---- SSE helpers ----
	public static Xmm AddPs( Xmm a, Xmm b ) => new( a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.W + b.W );
	public static Xmm SubPs( Xmm a, Xmm b ) => new( a.X - b.X, a.Y - b.Y, a.Z - b.Z, a.W - b.W );
	public static Xmm MulPs( Xmm a, Xmm b ) => new( a.X * b.X, a.Y * b.Y, a.Z * b.Z, a.W * b.W );
	public static Xmm DivPs( Xmm a, Xmm b ) => new(
		b.X != 0f ? a.X / b.X : 0f, b.Y != 0f ? a.Y / b.Y : 0f,
		b.Z != 0f ? a.Z / b.Z : 0f, b.W != 0f ? a.W / b.W : 0f );
	public static Xmm MinPs( Xmm a, Xmm b ) => new( MathF.Min( a.X, b.X ), MathF.Min( a.Y, b.Y ), MathF.Min( a.Z, b.Z ), MathF.Min( a.W, b.W ) );
	public static Xmm MaxPs( Xmm a, Xmm b ) => new( MathF.Max( a.X, b.X ), MathF.Max( a.Y, b.Y ), MathF.Max( a.Z, b.Z ), MathF.Max( a.W, b.W ) );
	public static Xmm AndPs( Xmm a, Xmm b ) => Xmm.FromU32( a.UX & b.UX, a.UY & b.UY, a.UZ & b.UZ, a.UW & b.UW );
	public static Xmm AndNPs( Xmm a, Xmm b ) => Xmm.FromU32( ~a.UX & b.UX, ~a.UY & b.UY, ~a.UZ & b.UZ, ~a.UW & b.UW );
	public static Xmm OrPs( Xmm a, Xmm b ) => Xmm.FromU32( a.UX | b.UX, a.UY | b.UY, a.UZ | b.UZ, a.UW | b.UW );
	public static Xmm XorPs( Xmm a, Xmm b ) => Xmm.FromU32( a.UX ^ b.UX, a.UY ^ b.UY, a.UZ ^ b.UZ, a.UW ^ b.UW );
	public static Xmm CmpLtPs( Xmm a, Xmm b ) => Xmm.FromU32( a.X < b.X ? 0xFFFFFFFFu : 0u, a.Y < b.Y ? 0xFFFFFFFFu : 0u, a.Z < b.Z ? 0xFFFFFFFFu : 0u, a.W < b.W ? 0xFFFFFFFFu : 0u );
	public static Xmm CmpLePs( Xmm a, Xmm b ) => Xmm.FromU32( a.X <= b.X ? 0xFFFFFFFFu : 0u, a.Y <= b.Y ? 0xFFFFFFFFu : 0u, a.Z <= b.Z ? 0xFFFFFFFFu : 0u, a.W <= b.W ? 0xFFFFFFFFu : 0u );
	public static Xmm CmpEqPs( Xmm a, Xmm b ) => Xmm.FromU32( a.X == b.X ? 0xFFFFFFFFu : 0u, a.Y == b.Y ? 0xFFFFFFFFu : 0u, a.Z == b.Z ? 0xFFFFFFFFu : 0u, a.W == b.W ? 0xFFFFFFFFu : 0u );
	public static Xmm MovLhPs( Xmm a, Xmm b ) => new( a.X, a.Y, b.X, b.Y );
	public static Xmm UnpcklPs( Xmm a, Xmm b ) => new( a.X, b.X, a.Y, b.Y );
	public static int MovMskPs( Xmm a ) => (int)(((a.UX >> 31) & 1u) | (((a.UY >> 31) & 1u) << 1) | (((a.UZ >> 31) & 1u) << 2) | (((a.UW >> 31) & 1u) << 3));
	public void Cdq() => Rdx = ((int)Rax < 0) ? 0xFFFFFFFFL : 0L;
	public void Idiv32( int divisor )
	{
		if ( divisor == 0 ) { Rax = 0; Rdx = 0; return; }
		long num = ((long)(int)Rdx << 32) | (uint)(int)Rax;
		Rax = (long)(uint)(int)(num / divisor);
		Rdx = (long)(uint)(int)(num % divisor);
	}
	public static Xmm CvtDq2Ps( Xmm a ) => new( a.IX, a.IY, a.IZ, a.IW );
	public static Xmm CvtTps2Dq( Xmm a ) => Xmm.FromU32( (uint)(int)a.X, (uint)(int)a.Y, (uint)(int)a.Z, (uint)(int)a.W );
	public static Xmm Pshufd( Xmm s, int imm ) => new( s.Lane( imm & 3 ), s.Lane( (imm >> 2) & 3 ), s.Lane( (imm >> 4) & 3 ), s.Lane( (imm >> 6) & 3 ) );
	public static Xmm Shufps( Xmm a, Xmm b, int imm ) => new( a.Lane( imm & 3 ), a.Lane( (imm >> 2) & 3 ), b.Lane( (imm >> 4) & 3 ), b.Lane( (imm >> 6) & 3 ) );

	// ---- RUI Runtime Vtable Dispatch (18 slots) ----
	public void Call( int vtableOffset )
	{
		switch ( vtableOffset )
		{
			case 0x000: // Lifted indirect call (TagVtable in Rax, Localize with TagStr in Rdx) or vtable+0x00 UI_Hide
				if ( (Rax >> 32) == 1 && (int)(Rax & 0xFFFF) != 0 )
				{
					Call( (int)(Rax & 0xFFFF) );
					break;
				}
				if ( (Rdx >> 32) is 7 or 8 )
				{
					var key = ResolveStr( Rdx );
					var arg1 = (R8 >> 32) is 7 or 8 ? ResolveStr( R8 ) : "";
					Rax = TagDataStr | (uint)State.RegisterString( LocalizeApexKey( key, arg1 ) );
					break;
				}
				State.Hidden = true;
				break;

			case 0x008:
				State.Hidden = true;
				break;

			case 0x018: // GetSizesBuffer() -> Vector4* (size_xxyy)
				Rax = TagSizes;
				break;

			case 0x020: // MeasureTextJob(inst, jobOffset, textIndex)
			{
				var jobOfs = (int)Rdx;
				var job = State.Asset.Jobs.FirstOrDefault( j => j.Offset == jobOfs && j.Type == 0 );
				if ( job.Words is not null )
				{
					var sz = ApexRuiText.Measure( State, job );
					Xmm0 = new Xmm( sz.x, sz.x, sz.y, sz.y );
				}
				else
				{
					Xmm0 = default;
				}
				break;
			}

			case 0x028: // GetGroupSize(inst, xfrmBegin, xfrmEnd, descXfrmBegin) -> size_xxyy in xmm0
			{
				var gsz = State.GetGroupSize( (int)Rdx, (int)R8, (int)R9 );
				Xmm0 = new Xmm( gsz.x, gsz.x, gsz.y, gsz.y );
				break;
			}

			case 0x030: // ApplyLayout (alternate vtable slot)
			case 0x038: // ApplyLayout(inst, endOfs)
				State.ApplyLayout( (int)Rdx, autoSize: false );
				break;

			case 0x040: // ApplyAutoSizeLayout(inst, endOfs)
				State.ApplyLayout( (int)Rdx, autoSize: true );
				break;

			case 0x048: // FormatInt / FormatPrintf(inst, fmtStr, val1, val2) -> strHandle
			{
				var fmt = ResolveStr( Rdx );
				string formatted;
				if ( fmt.Contains( "%i" ) && fmt.Contains( "%s" ) )
					formatted = fmt.Replace( "%i", ((int)R8).ToString( CultureInfo.InvariantCulture ) ).Replace( "%s", ResolveStr( R9 ) );
				else if ( fmt.Contains( "%s" ) )
					formatted = fmt.Replace( "%s", ResolveStr( R8 ) );
				else if ( fmt.Contains( "%i / %i" ) )
					formatted = $"{(int)R8} / {(int)R9}";
				else
					formatted = FormatPrintfInt( fmt, (int)R8 );
				Rax = TagDataStr | (uint)State.RegisterString( formatted );
				break;
			}

			case 0x050: // Localize / FormatLoc(inst, locKey, arg1) -> strHandle
			{
				var key = ResolveStr( Rdx );
				var arg1 = (R8 >> 32) is 7 or 8 ? ResolveStr( R8 ) : "";
				var loc = LocalizeApexKey( key, arg1 );
				Rax = TagDataStr | (uint)State.RegisterString( loc );
				break;
			}

			case 0x058: // Uppercase / PassString(inst, strHandle) -> strHandle
			{
				var s = LocalizeApexKey( ResolveStr( Rdx ) ).ToUpperInvariant();
				Rax = TagDataStr | (uint)State.RegisterString( s );
				break;
			}

			case 0x060: // FormatFloat(inst, fmtStr, floatVal) -> strHandle
			case 0x070: // FormatDuration / FormatNumber(inst, fmtStr, floatVal) -> strHandle
			{
				var fmt = ResolveStr( Rdx );
				var val = Xmm2.X != 0f ? Xmm2.X : Xmm1.X;
				var formatted = fmt.Contains( "%i" ) || fmt.Contains( "%d" ) || fmt.Contains( "%0" )
					? FormatPrintfInt( fmt, (int)MathF.Round( val ) )
					: FormatPrintfFloat( fmt, val );
				Rax = TagDataStr | (uint)State.RegisterString( formatted );
				break;
			}

			case 0x078: // IsRightToLeftLanguage() -> bool
				Rax = 0;
				break;

			case 0x088: // Color / luminance / sRGB helper(float4* p) -> xmm0
				Xmm0 = LoadXmm( Rcx );
				break;

			case 0x090: // SinNorm(float rotations) -> xmm0
				Xmm0 = new Xmm( MathF.Sin( Xmm0.X * MathF.Tau ) );
				break;

			case 0x0A0: // Random01(inst) -> xmm0
				Xmm0 = new Xmm( System.Random.Shared.NextSingle() );
				break;

			case 0x0C0: // LoadImage(inst, oldHandle, pathStr, guid) -> handle
			{
				var path = ResolveStr( R8 );
				var guid = (ulong)R9;
				Rax = State.RegisterImage( path, guid );
				break;
			}

			case 0x0E0: // Animate1D(inst, animIdx, float t) -> float in xmm0
			{
				var idx = (int)Rdx;
				var anims = State.Asset.Anims;
				if ( anims is not null && (uint)idx < (uint)anims.Length && anims[idx].Data is not null )
				{
					var v = anims[idx].Evaluate( Xmm2.X );
					Xmm0 = new Xmm( v.x );
				}
				else
				{
					Xmm0 = new Xmm( Math.Clamp( Xmm2.X, 0f, 1f ) );
				}
				break;
			}

			case 0x0E8: // Animate2D(inst, animIdx, float t) -> float2 in xmm0
			{
				var idx = (int)Rdx;
				var anims = State.Asset.Anims;
				if ( anims is not null && (uint)idx < (uint)anims.Length && anims[idx].Data is not null )
				{
					var v = anims[idx].Evaluate( Xmm2.X );
					Xmm0 = new Xmm( v.x, v.y, 0f, 0f );
				}
				else
				{
					var t = Math.Clamp( Xmm2.X, 0f, 1f );
					Xmm0 = new Xmm( t, t, 0f, 0f );
				}
				break;
			}

			case 0x0F0: // Animate3D(inst, animIdx, float t) -> float3 in xmm0
			{
				var idx = (int)Rdx;
				var anims = State.Asset.Anims;
				if ( anims is not null && (uint)idx < (uint)anims.Length && anims[idx].Data is not null )
				{
					var v = anims[idx].Evaluate( Xmm2.X );
					Xmm0 = new Xmm( v.x, v.y, v.z, 0f );
				}
				else
				{
					Xmm0 = EvaluateColorRamp( idx, Math.Clamp( Xmm2.X, 0f, 1f ) );
				}
				break;
			}

			case 0x0F8: // Animate4D(inst, animIdx, float t) -> float4 in xmm0
			{
				var idx = (int)Rdx;
				var anims = State.Asset.Anims;
				if ( anims is not null && (uint)idx < (uint)anims.Length && anims[idx].Data is not null )
				{
					var v = anims[idx].Evaluate( Xmm2.X );
					Xmm0 = new Xmm( v.x, v.y, v.z, v.w );
				}
				else
				{
					Xmm0 = EvaluateColorRamp( idx, Math.Clamp( Xmm2.X, 0f, 1f ) );
				}
				break;
			}

			case 0x108: // GetFontId(fontNameStr) -> int
				Rax = ApexAssets.ResolveRuiFontId( ResolveStr( Rcx ) );
				break;

			case 0x110: // GetGameColor(inst, colorId = rdx, index = r8) -> float4 in xmm0
				Xmm0 = EvaluateGameColor( (int)Rdx, (int)R8, State.ReticleColor );
				break;
		}
	}

	private static Xmm EvaluateGameColor( int colorId, int index, Vector4 reticleColor )
	{
		// Apex Legends RUI color palette lookup (rdx = colorId, r8 = tier/squad index)
		return colorId switch
		{
			// 27 = Loot / Evo Armor / Shield Tier color (0=Empty, 1=White, 2=Blue, 3=Purple, 4=Gold, 5=Mythic Red)
			27 => index switch
			{
				0 => new Xmm( 0.55f, 0.55f, 0.55f, 1.0f ),
				1 => new Xmm( 0.86f, 0.86f, 0.86f, 1.0f ),
				2 => new Xmm( 0.14f, 0.56f, 1.00f, 1.0f ),
				3 => new Xmm( 0.66f, 0.24f, 1.00f, 1.0f ),
				4 => new Xmm( 1.00f, 0.78f, 0.14f, 1.0f ),
				_ => new Xmm( 1.00f, 0.20f, 0.14f, 1.0f ),
			},
			// 3 = Squad Member color (0=Green, 1=Blue, 2=Orange)
			3 => index switch
			{
				0 => new Xmm( 0.14f, 0.86f, 0.44f, 1.0f ),
				1 => new Xmm( 0.20f, 0.66f, 1.00f, 1.0f ),
				2 => new Xmm( 1.00f, 0.54f, 0.14f, 1.0f ),
				_ => new Xmm( 0.85f, 0.85f, 0.85f, 1.0f ),
			},
			// 141 = Active heal / consumable progress accent
			141 => new Xmm( 0.28f, 0.94f, 0.54f, 1.0f ),
			// 185 = Mythic / Care-package red
			185 => new Xmm( 1.00f, 0.22f, 0.16f, 1.0f ),
			// 31 / 76 = Neutral HUD white/grey
			31 or 76 => new Xmm( 0.90f, 0.90f, 0.90f, 1.0f ),
			// Custom weapon reticle colors
			_ => new Xmm( reticleColor.x, reticleColor.y, reticleColor.z, reticleColor.w ),
		};
	}

	private static Xmm EvaluateColorRamp( int paletteIdx, float frac )
	{
		// Palette 0 = standard weapon ammo counter ramp (cyan-white full -> amber mid -> red <= 25% low ammo).
		// Palette 1/2 = heat/charge/energize ramps (cool cyan -> orange -> blazing red-white).
		if ( paletteIdx == 1 )
		{
			if ( frac < 0.5f ) return new Xmm( MathX.Lerp( 0.25f, 1.0f, frac * 2f ), MathX.Lerp( 0.85f, 0.72f, frac * 2f ), MathX.Lerp( 1.0f, 0.15f, frac * 2f ), 1f );
			return new Xmm( 1.0f, MathX.Lerp( 0.72f, 0.15f, (frac - 0.5f) * 2f ), 0.08f, 1f );
		}
		if ( frac <= 0.25f ) return new Xmm( 1.0f, 0.12f, 0.06f, 1.0f );
		if ( frac <= 0.45f )
		{
			var t = (frac - 0.25f) / 0.20f;
			return new Xmm( MathX.Lerp( 1.0f, 0.35f, t ), MathX.Lerp( 0.55f, 0.85f, t ), MathX.Lerp( 0.08f, 1.0f, t ), 1.0f );
		}
		return new Xmm( 0.35f, 0.85f, 1.0f, 1.0f );
	}

	private static string FormatPrintfInt( string fmt, int val )
	{
		if ( string.IsNullOrEmpty( fmt ) ) return val.ToString( CultureInfo.InvariantCulture );
		if ( fmt == "0%i" ) return val < 10 ? $"0{val}" : val.ToString( CultureInfo.InvariantCulture );
		if ( fmt == "%i" ) return val.ToString( CultureInfo.InvariantCulture );
		if ( fmt == "%02i" ) return val.ToString( "00", CultureInfo.InvariantCulture );
		if ( fmt == "%ix" ) return $"{val}x";
		if ( fmt == "x%i" ) return $"x{val}";
		if ( fmt == "%i%%" ) return $"{val}%";
		return fmt.Replace( "%i", val.ToString( CultureInfo.InvariantCulture ) )
			.Replace( "%d", val.ToString( CultureInfo.InvariantCulture ) )
			.Replace( "%%", "%" )
			.Replace( "%s", "" );
	}

	private static string FormatPrintfFloat( string fmt, float val )
	{
		if ( string.IsNullOrEmpty( fmt ) || fmt == "%.1f" ) return val.ToString( "0.0", CultureInfo.InvariantCulture );
		if ( fmt == "%.0f" ) return val.ToString( "0", CultureInfo.InvariantCulture );
		return fmt.Replace( "%.1f", val.ToString( "0.0", CultureInfo.InvariantCulture ) ).Replace( "%.2f", val.ToString( "0.00", CultureInfo.InvariantCulture ) ).Replace( "%f", val.ToString( "0.0", CultureInfo.InvariantCulture ) );
	}

	internal static string LocalizeApexKey( string key, string arg1 = "" ) => key switch
	{
		"#NO_AMMO" => "EMPTY",
		"#HEMLOK_AMMO_COUNTER_SINGLE" or "#WPN_TOGGLE_SINGLE" or "#WEAPON_TOGGLE_SINGLE" or "#WEAPON_TOGGLE/SINGLE" => "SINGLE",
		"#HEMLOK_AMMO_COUNTER_BURST" or "#WPN_TOGGLE_BURST" or "#WEAPON_TOGGLE_BURST" or "#WEAPON_TOGGLE/BURST" => "BURST",
		"#HEMLOK_AMMO_COUNTER_AUTO" or "#WPN_TOGGLE_AUTO" or "#WEAPON_TOGGLE_AUTO" or "#WEAPON_TOGGLE/AUTO" => "AUTO",
		"#SCOPE_METERS" => "M",
		"#ABBREVIATION_METERS" => "m",
		"#SCOPE_AMMO" => "AMMO",
		"#SCOPE_MAG" => "MAG",
		"#HUD_ABILITY_RECHARGE_REMAINING_SEC" => string.IsNullOrEmpty( arg1 ) ? "s" : $"{arg1}s",
		"#HUD_ABILITY_RECHARGE_REMAINING_PRECENTAGE" => string.IsNullOrEmpty( arg1 ) ? "%" : $"{arg1}%",
		"#NEXT_LVL_N_XP" => string.IsNullOrEmpty( arg1 ) ? "EVO" : $"{arg1} TO NEXT EVO",
		"#LOOT_EVOLVING_ARMOR_NEXT_EVO" => string.IsNullOrEmpty( arg1 ) ? "NEXT EVO" : $"{arg1} TO NEXT EVO",
		"#LOOT_EVOLVING_ARMOR_MAX_EVO" => "MAX EVO",
		"#MAX_LEVEL" => "MAX EVO",
		"#SURVIVAL_BLEEDING_OUT" => "BLEEDING OUT",
		"#SILENCED" => "SILENCED",
		"%$rui/menu/challenges/challenges_icon_infinity_for_string%" or "%$models/weapons/attachments/infinity_symbol%" => "∞",
		"%weaponcycle%" => "1/2",
		"%weaponSelectPrimary0%" => "1",
		"%weaponSelectPrimary1%" => "2",
		"%scriptCommand3%" => "B",
		"%scriptCommand4%" => "4",
		"%weaponSelectOrdnance%" => "G",
		_ when key.Contains( "toggle/auto", StringComparison.OrdinalIgnoreCase ) => "AUTO",
		_ when key.Contains( "toggle/burst", StringComparison.OrdinalIgnoreCase ) => "BURST",
		_ when key.Contains( "toggle/single", StringComparison.OrdinalIgnoreCase ) => "SINGLE",
		_ when key.StartsWith( '#' ) => key[1..].Replace( '_', ' ' ),
		_ => StripApexTextTags( key ),
	};

	internal static string StripApexTextTags( string s )
	{
		if ( string.IsNullOrEmpty( s ) ) return "";
		if ( s.IndexOf( '`' ) < 0 && s.IndexOf( '%' ) < 0 ) return s;
		var r = s.Replace( "%scriptCommand3%", "B" )
			.Replace( "%scriptCommand4%", "4" )
			.Replace( "%weaponSelectOrdnance%", "G" )
			.Replace( "%weaponcycle%", "1/2" );
		if ( r.IndexOf( '`' ) < 0 ) return r;
		var sb = new System.Text.StringBuilder( r.Length );
		for ( var i = 0; i < r.Length; i++ )
		{
			if ( r[i] == '`' && i + 1 < r.Length && r[i + 1] is >= '0' and <= '9' ) { i++; continue; }
			sb.Append( r[i] );
		}
		return sb.ToString();
	}
}

/// <summary>
/// Renders a live Apex Legends <see cref="ApexRuiState"/> onto a target <see cref="Rect"/> using real <c>ui</c> v43
/// transforms, rotations, styles, <c>uiia</c> v2 images, and <c>font</c> v12 SDF text.
/// </summary>
internal static class ApexRuiRenderer
{
	private static bool _linear;
	internal static float PixelScale { get; private set; } = 1f;

	public static void Draw( Painter painter, ApexRuiState s, Rect target, bool linear = true )
	{
		if ( s is null || s.Hidden ) return;
		_linear = linear;
		var a = s.Asset;

		// Ensure layout has been initialized & run to completion (if the lifted script didn't already finish it)
		if ( s.ActualRes.x <= 1f || s.ActualRes.y <= 1f )
			s.ResetLayout( a.Size );
		if ( a.TransformOpBytes is { Length: > 0 } raw && s.LayoutBytePos < raw.Length )
			s.ApplyLayout( raw.Length, autoSize: false );

		var res = s.ActualRes;
		var scale = target.Size / res;
		PixelScale = MathF.Max( scale.x, scale.y );

		using var scope = painter.Scope();
		painter.Translate( target.Position );
		painter.Scale( scale );

		var xfrms = s.Xfrms;
		foreach ( var job in a.Jobs )
		{
			if ( job.Words.Length < 5 ) continue;
			// Single-byte drawFlags check (bits 0..1 hide widget)
			if ( (s.B( job.Words[1] ) & 3) != 0 ) continue;
			const float vis = 1f;
			var tfIdx = Math.Clamp( (int)job.Words[2], 0, xfrms.Length - 1 );
			var xf = xfrms[tfIdx];
			var orgPx = xf.Org * res;
			var gxPx = xf.GradX * res;
			var gyPx = xf.GradY * res;
			var wLen = gxPx.Length;
			var hLen = gyPx.Length;
			if ( wLen <= 0.01f || hLen <= 0.01f ) continue;

			using var jobScope = painter.Scope();

			// Scissor clipping via clipXfrmIdx (job.Words[3]) when present
			var clipIdx = (int)job.Words[3];
			if ( clipIdx > 2 && clipIdx < xfrms.Length )
			{
				var clipRect = xfrms[clipIdx].Bounds( res );
				if ( clipRect.Width <= 0.01f || clipRect.Height <= 0.01f ) continue;
				painter.Clip( clipRect );
			}

			// Transform painter into exact 2D affine widget frame [0..wLen, 0..hLen]
			var det = gxPx.x * gyPx.y - gxPx.y * gyPx.x;
			var rotDeg = MathF.Atan2( gxPx.y, gxPx.x ).RadianToDegree();
			var localRect = new Rect( 0f, 0f, wLen, hLen );
			painter.Translate( orgPx );
			if ( MathF.Abs( rotDeg ) > 1e-3f )
				painter.Rotate( rotDeg );
			if ( det < 0f )
				painter.Scale( new Vector2( 1f, -1f ) );

			if ( job.Type == 1 ) DrawImage( painter, s, job, localRect, vis );
			else if ( job.Type == 0 ) ApexRuiText.Draw( painter, s, job, localRect, vis );
			else if ( job.Type == 2 ) DrawEllipse( painter, s, job, localRect, vis );
		}
	}

	private static bool IsWhiteLiteral( string path ) =>
		string.IsNullOrEmpty( path )
		|| path.EndsWith( "white_solid", StringComparison.OrdinalIgnoreCase )
		|| path.EndsWith( "white_viewmodel", StringComparison.OrdinalIgnoreCase )
		|| path.Equals( "white", StringComparison.OrdinalIgnoreCase )
		|| path.EndsWith( "whitemult", StringComparison.OrdinalIgnoreCase );

	private static Color ReadStyleColor( ApexRuiState s, ushort[] style, float vis, bool modulateByTex1Mid = false )
	{
		if ( style is null || style.Length < 5 ) return Color.White.WithAlpha( vis );
		var r = s.F( style[1] );
		var g = s.F( style[2] );
		var b = s.F( style[3] );
		var a = s.F( style[4] ) * vis;
		if ( modulateByTex1Mid && style.Length >= 13 )
		{
			// Secondary noise texture modulates the emitter field by lerp(tex1_colorMin, tex1_colorMax, noise).
			// Scale alpha by the noise midpoint luminance so additive emitter flares stay translucent and bright.
			var mR = 0.5f * (s.F( style[5] ) + s.F( style[9] ));
			var mG = 0.5f * (s.F( style[6] ) + s.F( style[10] ));
			var mB = 0.5f * (s.F( style[7] ) + s.F( style[11] ));
			var mA = 0.5f * (s.F( style[8] ) + s.F( style[12] ));
			var lum = Math.Clamp( (mR + mG + mB) / 3f, 0f, 1f );
			a *= mA * lum;
		}
		if ( style.Length >= 17 )
		{
			var ta = s.F( style[16] );
			if ( ta > 0f && ta < 10f )
			{
				r *= s.F( style[13] );
				g *= s.F( style[14] );
				b *= s.F( style[15] );
				a *= ta;
			}
		}
		return Linear( r, g, b, a );
	}

	private static void DrawImage( Painter painter, ApexRuiState s, ApexRuiAsset.Job job, Rect rect, float vis )
	{
		var w = job.Words;
		if ( w.Length < 14 ) return;
		var img1 = s.ImageAt( w[4] );
		var img2 = w.Length >= 21 ? s.ImageAt( w[5] ) : null;
		if ( img1 is null && img2 is null ) return;

		var styleIdx = w[^1] & 0xFF;
		var style = styleIdx < s.Asset.Styles.Length ? s.Asset.Styles[styleIdx] : null;
		var modulateByNoise = img2 is { Path: { Length: > 0 } n2 } && n2.Contains( "noise", StringComparison.OrdinalIgnoreCase );
		var color = ReadStyleColor( s, style, vis, modulateByTex1Mid: modulateByNoise );
		if ( color.a <= 0.002f ) return;

		var crop0 = new Vector2( Math.Clamp( s.F( w[6] ), 0f, 1f ), Math.Clamp( s.F( w[7] ), 0f, 1f ) );
		var crop1 = new Vector2( Math.Clamp( s.F( w[8] ), 0f, 1f ), Math.Clamp( s.F( w[9] ), 0f, 1f ) );
		if ( crop1.x <= crop0.x || crop1.y <= crop0.y ) return;
		var uv0 = new Vector2( s.F( w[10] ), s.F( w[11] ) );
		var uv1 = new Vector2( s.F( w[12] ), s.F( w[13] ) );
		if ( uv0 == uv1 ) { uv0 = Vector2.Zero; uv1 = Vector2.One; }

		var drawn = new Rect( rect.Position + crop0 * rect.Size, (crop1 - crop0) * rect.Size );

		// In Apex ui v43, Type=1 jobs can carry two textures (w[4] and w[5]):
		// - If w[5] is a mask/gradient (e.g. weapon_icon_mask, madmaggie_passive_frame_mask, gradient_ud), w[4] is the real foreground image!
		// - If w[5] is "white" and w[4] is a shape mask (slanted_mask, ultimate_frame_mask, weapon_info_mask, compass_fade), draw w[4] tinted by color!
		// - Otherwise w[4] is the stencil mask and w[5] is the masked foreground icon/strip (compass_flat, tactical_*, ultimate_*, loot_*, grenade_*)!
		if ( img2 is { } fg && !string.IsNullOrEmpty( fg.Path ) )
		{
			var primaryIsReal = img1 is { } p1Check && !string.IsNullOrEmpty( p1Check.Path )
				&& !IsWhiteLiteral( p1Check.Path ) && !p1Check.Path.Contains( "_mask", StringComparison.OrdinalIgnoreCase );
			var fgIsSecondaryOverlay = fg.Path.Contains( "_mask", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "gradient", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "noise", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.EndsWith( "rui/glow", StringComparison.OrdinalIgnoreCase )
				|| (primaryIsReal && fg.Path.Contains( "ammo_bars", StringComparison.OrdinalIgnoreCase ));

			if ( fgIsSecondaryOverlay )
			{
				if ( img1 is { } p1 && !string.IsNullOrEmpty( p1.Path ) && !IsWhiteLiteral( p1.Path ) )
				{
					var a1 = Vector2.Lerp( uv0, uv1, crop0 );
					var b1 = Vector2.Lerp( uv0, uv1, crop1 );
					ApexRuiImages.Draw( painter, p1.Path, p1.Guid, drawn, a1, b1, color );
				}
				else if ( fg.Path.Contains( "_mask", StringComparison.OrdinalIgnoreCase ) )
				{
					// Solid white + shape mask (e.g. health_bar_mask): draw the mask shape itself tinted by color!
					var a1 = Vector2.Lerp( uv0, uv1, crop0 );
					var b1 = Vector2.Lerp( uv0, uv1, crop1 );
					ApexRuiImages.Draw( painter, fg.Path, fg.Guid, drawn, a1, b1, color, allowMask: true );
				}
				return;
			}

			if ( IsWhiteLiteral( fg.Path ) )
			{
				// Mask + solid fill: draw the mask shape itself tinted by the style color (authentic slanted/hex backing)!
				if ( img1 is { } maskImg && !string.IsNullOrEmpty( maskImg.Path ) )
				{
					var ma = Vector2.Lerp( uv0, uv1, crop0 );
					var mb = Vector2.Lerp( uv0, uv1, crop1 );
					ApexRuiImages.Draw( painter, maskImg.Path, maskImg.Guid, drawn, ma, mb, color, allowMask: true );
				}
				return;
			}

			// Skip unclipped square pattern overlays that require GPU stencil clipping against slanted/hex masks
			if ( fg.Path.Contains( "ultimate_fill", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "menu_scanlines", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "cooldown_gradient", StringComparison.OrdinalIgnoreCase ) )
				return;

			// Compute exact Layer-2 UVs from w[14..20]: pivot(14,15), offset(17,18), scale(19,20)!
			var piv = new Vector2( s.F( w[14] ), s.F( w[15] ) );
			var ofs = new Vector2( s.F( w[17] ), s.F( w[18] ) );
			var scl = new Vector2( s.F( w[19] ), s.F( w[20] ) );
			if ( MathF.Abs( scl.x ) < 1e-4f ) scl.x = 1f;
			if ( MathF.Abs( scl.y ) < 1e-4f ) scl.y = 1f;

			var a2 = piv + (Vector2.Lerp( uv0, uv1, crop0 ) - piv) * scl + ofs;
			var b2 = piv + (Vector2.Lerp( uv0, uv1, crop1 ) - piv) * scl + ofs;

			// Wrapping strips (compass_flat ticks, scanlines, hashmarks, ammo_line pips) tile seamlessly; icons clamp to their [0..1] sub-rect!
			var isRepeatingStrip = fg.Path.Contains( "compass_flat", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "scanlines", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "hashmarks", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "shield_", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "ammo_line", StringComparison.OrdinalIgnoreCase )
				|| fg.Path.Contains( "ammo_bar", StringComparison.OrdinalIgnoreCase )
				|| IsWhiteLiteral( img1?.Path );

			if ( !isRepeatingStrip && (MathF.Abs( scl.x ) > 1.02f || MathF.Abs( scl.y ) > 1.02f || MathF.Abs( ofs.x ) > 0.01f || MathF.Abs( ofs.y ) > 0.01f) )
			{
				var span = b2 - a2;
				if ( MathF.Abs( span.x ) < 1e-4f || MathF.Abs( span.y ) < 1e-4f ) return;
				var t0x = Math.Clamp( (0f - a2.x) / span.x, 0f, 1f );
				var t1x = Math.Clamp( (1f - a2.x) / span.x, 0f, 1f );
				var t0y = Math.Clamp( (0f - a2.y) / span.y, 0f, 1f );
				var t1y = Math.Clamp( (1f - a2.y) / span.y, 0f, 1f );
				var loX = MathF.Min( t0x, t1x ); var hiX = MathF.Max( t0x, t1x );
				var loY = MathF.Min( t0y, t1y ); var hiY = MathF.Max( t0y, t1y );
				if ( hiX <= loX + 0.001f || hiY <= loY + 0.001f ) return;
				var subRect = new Rect(
					drawn.Left + loX * drawn.Width,
					drawn.Top + loY * drawn.Height,
					(hiX - loX) * drawn.Width,
					(hiY - loY) * drawn.Height );
				var u0c = new Vector2( Math.Clamp( MathX.Lerp( a2.x, b2.x, loX ), 0f, 1f ), Math.Clamp( MathX.Lerp( a2.y, b2.y, loY ), 0f, 1f ) );
				var u1c = new Vector2( Math.Clamp( MathX.Lerp( a2.x, b2.x, hiX ), 0f, 1f ), Math.Clamp( MathX.Lerp( a2.y, b2.y, hiY ), 0f, 1f ) );
				ApexRuiImages.Draw( painter, fg.Path, fg.Guid, subRect, u0c, u1c, color, allowMask: true );
			}
			else
			{
				ApexRuiImages.Draw( painter, fg.Path, fg.Guid, drawn, a2, b2, color, allowMask: true );
			}
			return;
		}

		if ( img1 is not { } primary ) return;
		var a = Vector2.Lerp( uv0, uv1, crop0 );
		var b = Vector2.Lerp( uv0, uv1, crop1 );
		ApexRuiImages.Draw( painter, primary.Path, primary.Guid, drawn, a, b, color );
	}

	private static void DrawEllipse( Painter painter, ApexRuiState s, ApexRuiAsset.Job job, Rect rect, float vis )
	{
		var w = job.Words;
		var styleIdx = w[^1] & 0xFF;
		var style = styleIdx < s.Asset.Styles.Length ? s.Asset.Styles[styleIdx] : null;
		var color = ReadStyleColor( s, style, vis );
		if ( color.a <= 1e-5f ) return;

		var cx = rect.Center.x;
		var cy = rect.Center.y;
		var rx = rect.Width * 0.5f;
		var ry = rect.Height * 0.5f;

		if ( style is { Length: >= 28 } && style[0] == 2 )
		{
			var arcMin = s.F( style[23] );
			var arcMax = s.F( style[24] );
			var radX = s.F( style[25] );
			var radY = s.F( style[26] );
			var thickness = s.F( style[27] );
			if ( radX > 1e-3f && radX <= 2f ) rx *= radX;
			if ( radY > 1e-3f && radY <= 2f ) ry *= radY;

			var span = arcMax - arcMin;
			if ( MathF.Abs( span ) < 1e-4f ) span = 1f;
			var fullCircle = MathF.Abs( span ) >= 0.999f;
			var strokePx = thickness > 1e-4f ? thickness * MathF.Min( rect.Width, rect.Height ) * 0.5f : 0f;

			if ( fullCircle && MathF.Abs( rx - ry ) < 0.5f )
			{
				if ( strokePx > 0.25f && strokePx < rx )
				{
					painter.Fill = Fill.None;
					painter.Stroke = new Stroke( color, strokePx );
					painter.Circle( new Vector2( cx, cy ), rx - strokePx * 0.5f );
				}
				else
				{
					painter.Stroke = Stroke.None;
					painter.Fill = Fill.Solid( color );
					painter.Circle( new Vector2( cx, cy ), rx );
				}
				return;
			}

			// Draw smooth polyline arc/ellipse (partial radial rings like Bocek charge, heal ring, ultimate ring!)
			var segs = Math.Clamp( (int)MathF.Ceiling( MathF.Abs( span ) * 48f ), 8, 64 );
			var rEffX = strokePx > 0.25f ? MathF.Max( 0.5f, rx - strokePx * 0.5f ) : rx;
			var rEffY = strokePx > 0.25f ? MathF.Max( 0.5f, ry - strokePx * 0.5f ) : ry;
			var startRad = arcMin * MathF.Tau - MathF.PI * 0.5f;
			var endRad = arcMax * MathF.Tau - MathF.PI * 0.5f;
			var sw = strokePx > 0.25f ? strokePx : MathF.Max( 1.5f, MathF.Min( rx, ry ) * 0.12f );
			painter.Fill = Fill.None;
			painter.Stroke = new Stroke( color, sw );
			var prev = new Vector2( cx + MathF.Cos( startRad ) * rEffX, cy + MathF.Sin( startRad ) * rEffY );
			for ( var i = 1; i <= segs; i++ )
			{
				var a = MathX.Lerp( startRad, endRad, i / (float)segs );
				var cur = new Vector2( cx + MathF.Cos( a ) * rEffX, cy + MathF.Sin( a ) * rEffY );
				painter.Line( prev, cur );
				prev = cur;
			}
			return;
		}

		painter.Stroke = Stroke.None;
		painter.Fill = Fill.Solid( color );
		painter.Circle( rect.Center, MathF.Min( rx, ry ) );
	}

	public static Color Linear( float r, float g, float b, float a )
	{
		static float Encode( float x ) => x <= 0.0031308f ? MathF.Max( x, 0f ) * 12.92f : 1.055f * MathF.Pow( x, 1f / 2.4f ) - 0.055f;
		if ( _linear ) return new Color( MathF.Max( r, 0f ), MathF.Max( g, 0f ), MathF.Max( b, 0f ), Math.Clamp( a, 0f, 1f ) );
		return new Color( Encode( r ), Encode( g ), Encode( b ), Math.Clamp( a, 0f, 1f ) );
	}
}

/// <summary>Draws real Apex Legends <c>uiia</c> v2 UI images onto RUI canvases, including tiled/repeated and mirrored UVs.</summary>
internal static class ApexRuiImages
{
	public static void Draw( Painter painter, string path, ulong guid, Rect rect, Vector2 uv0, Vector2 uv1, Color color, bool allowMask = false )
	{
		if ( rect.Width <= 0.01f || rect.Height <= 0.01f ) return;
		if ( path.Contains( "menu_vignette", StringComparison.OrdinalIgnoreCase )
			|| path.EndsWith( "black_bar", StringComparison.OrdinalIgnoreCase ) ) return;
		if ( !allowMask )
		{
			if ( path.Contains( "compass_fade", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "player_info_evo_frame_mask", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "shield_mask", StringComparison.OrdinalIgnoreCase )
				|| path.Contains( "health_bar_mask", StringComparison.OrdinalIgnoreCase ) )
				return;
			if ( path.Contains( "_mask", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( path.EndsWith( "slanted_mask", StringComparison.OrdinalIgnoreCase )
					|| path.EndsWith( "weapon_info_mask", StringComparison.OrdinalIgnoreCase )
					|| path.EndsWith( "ultimate_frame_mask", StringComparison.OrdinalIgnoreCase ) )
				{
					color = new Color( 0.05f, 0.07f, 0.10f, Math.Clamp( color.a * 0.80f, 0.30f, 0.86f ) );
				}
				else
				{
					return;
				}
			}
		}
		if ( path.EndsWith( "crosshair_dot", StringComparison.OrdinalIgnoreCase ) )
		{
			// crosshair_dot is a 4x4 additive texture with opaque black border pixels (0,0,0,255); draw a clean circular dot with zero dark box!
			var r = MathF.Min( rect.Width, rect.Height ) * 0.30f;
			if ( r > 0.25f )
			{
				painter.Stroke = Stroke.None;
				painter.Fill = Fill.Solid( color );
				painter.Circle( rect.Center, r );
			}
			return;
		}
		if ( path.EndsWith( "white_solid", StringComparison.OrdinalIgnoreCase )
			|| path.EndsWith( "white_viewmodel", StringComparison.OrdinalIgnoreCase )
			|| path.Equals( "white", StringComparison.OrdinalIgnoreCase )
			|| path.EndsWith( "whitemult", StringComparison.OrdinalIgnoreCase ) )
		{
			Quad( painter, rect, null, Vector2.Zero, Vector2.One, color );
			return;
		}

		var assets = Mount();
		if ( assets is null ) return;
		var tex = assets.LoadUiIconByGuid( guid, path );
		if ( tex is null ) return;

		var span = uv1 - uv0;
		var min = Vector2.Min( uv0, uv1 );
		var max = Vector2.Max( uv0, uv1 );
		var mirror = new Vector2( span.x < 0 ? -1 : 1, span.y < 0 ? -1 : 1 );

		// Single non-repeating quad fast path
		if ( min.x >= -0.001f && min.y >= -0.001f && max.x <= 1.001f && max.y <= 1.001f )
		{
			Quad( painter, rect, tex, Vector2.Clamp( min, Vector2.Zero, Vector2.One ), Vector2.Clamp( max, Vector2.Zero, Vector2.One ), color, mirror );
			return;
		}

		// Repeating UVs (bullet/shell strips, scanlines, ammo pips)
		Vector2 At( Vector2 uv ) => rect.Position + new Vector2( span.x == 0 ? 0 : (uv.x - uv0.x) / span.x, span.y == 0 ? 0 : (uv.y - uv0.y) / span.y ) * rect.Size;
		for ( var cy = MathF.Floor( min.y ); cy < max.y && cy < min.y + 48; cy++ )
		{
			for ( var cx = MathF.Floor( min.x ); cx < max.x && cx < min.x + 48; cx++ )
			{
				var cell = new Vector2( cx, cy );
				var lo = Vector2.Max( min, cell );
				var hi = Vector2.Min( max, cell + Vector2.One );
				if ( lo.x >= hi.x || lo.y >= hi.y ) continue;
				var p0 = At( lo );
				var p1 = At( hi );
				var drawn = new Rect( Vector2.Min( p0, p1 ), Vector2.Max( p0, p1 ) - Vector2.Min( p0, p1 ) );
				Quad( painter, drawn, tex, lo - cell, hi - cell, color, mirror );
			}
		}
	}

	private static void Quad( Painter painter, Rect rect, Texture tex, Vector2 a0, Vector2 a1, Color color, Vector2? mirror = null )
	{
		var isFullUv = a0.x <= 0.001f && a0.y <= 0.001f && a1.x >= 0.999f && a1.y >= 0.999f;
		var isMirrored = mirror is { } m && m != Vector2.One;
		if ( tex is not null && isFullUv && !isMirrored )
		{
			painter.Texture( tex, rect, color );
			return;
		}

		using var scope = painter.Scope();
		if ( isMirrored )
		{
			var center = rect.Center;
			painter.Translate( center );
			painter.Scale( mirror.Value );
			painter.Translate( -center );
		}
		painter.Stroke = Stroke.None;
		if ( tex is null )
		{
			painter.Fill = Fill.Solid( color );
			painter.Rect( rect );
		}
		else if ( isFullUv )
		{
			painter.Texture( tex, rect, color );
		}
		else
		{
			var d = a1 - a0;
			var sx = MathF.Abs( d.x ) > 1e-4f ? rect.Width / d.x : rect.Width;
			var sy = MathF.Abs( d.y ) > 1e-4f ? rect.Height / d.y : rect.Height;
			painter.Clip( rect );
			painter.Texture( tex, new Rect( rect.Left - a0.x * sx, rect.Top - a0.y * sy, sx, sy ), color );
		}
	}

	internal static ApexAssets Mount() => (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;
}

/// <summary>
/// Rasterizes real Apex Legends <c>font</c> v12 SDF glyphs with gradient-based 1px antialiasing and per-size caching.
/// </summary>
internal static class ApexRuiText
{
	private static readonly Dictionary<(int Font, int Codepoint, int PixelsPerEm), (Texture Texture, ApexRuiFont.Glyph Glyph)> Glyphs = [];
	private static readonly int[] EmSteps = [16, 24, 32, 48, 64, 96, 128, 192, 256, 384, 512, 768];

	private static (ApexRuiFont Font, float Size, float Stretch, Color Color, float ShadowAlpha, Vector2 ShadowOffset, float BaselineShift, float Kerning) Style( ApexRuiState s, ApexRuiAsset.Job job, float vis )
	{
		var styleIdx = job.Words[4] & 0xFF;
		var style = styleIdx < s.Asset.Styles.Length ? s.Asset.Styles[styleIdx] : null;
		if ( style is null || style.Length < 29 || style[0] != 0 ) return default;
		var fontId = s.I( style[22] );
		var font = ApexRuiImages.Mount()?.GetRuiFont( fontId );
		var size = s.F( style[27] );
		if ( size <= 0.1f ) size = 32f;
		var stretch = s.F( style[28] );
		if ( stretch <= 0.05f ) stretch = 1f;
		var r = s.F( style[1] );
		var g = s.F( style[2] );
		var b = s.F( style[3] );
		var a = s.F( style[4] ) * vis;
		if ( style.Length >= 17 )
		{
			var ta = s.F( style[16] );
			if ( ta > 0f && ta < 10f ) { r *= s.F( style[13] ); g *= s.F( style[14] ); b *= s.F( style[15] ); a *= ta; }
		}
		var color = ApexRuiRenderer.Linear( r, g, b, a );
		var shadowAlpha = Math.Clamp( s.F( style[23] ), 0f, 1f );
		var shadowOff = new Vector2( s.F( style[24] ), s.F( style[25] ) );
		var baselineShift = style.Length > 32 ? s.F( style[32] ) : 0f;
		var kerning = style.Length > 33 ? s.F( style[33] ) : 0f;
		return (font, size, stretch, color, shadowAlpha, shadowOff, baselineShift, kerning);
	}

	public static Vector2 Measure( ApexRuiState s, ApexRuiAsset.Job job )
	{
		var (font, size, stretch, _, _, _, _, kerning) = Style( s, job, 1f );
		if ( font is null ) return default;
		var text = ApexRuiVm.StripApexTextTags( s.TextAt( job.Words[6] ) );
		var width = 0f;
		foreach ( var c in text )
			width += (font.Find( c )?.Advance ?? 0.45f) * size * stretch + kerning;
		return new Vector2( width, (font.Ascent + font.Descent) * size );
	}

	public static void Draw( Painter painter, ApexRuiState s, ApexRuiAsset.Job job, Rect rect, float vis )
	{
		var (font, size, stretch, color, shadowAlpha, shadowOff, baselineShift, kerning) = Style( s, job, vis );
		if ( font is null || color.a <= 1e-5f ) return;
		var text = ApexRuiVm.StripApexTextTags( s.TextAt( job.Words[6] ) );
		if ( string.IsNullOrEmpty( text ) ) return;

		var totalW = 0f;
		foreach ( var c in text )
			totalW += (font.Find( c )?.Advance ?? 0.45f) * size * stretch + kerning;
		var totalH = (font.Ascent + font.Descent) * size;

		// Fit-to-width / fit-to-height auto-scaling (float pixel limits in job.Words[7] & [8]; 1e9 = unlimited).
		if ( job.Words.Length > 8 )
		{
			var fitW = s.F( job.Words[7] );
			var fitH = s.F( job.Words[8] );
			var shrink = 1f;
			if ( fitW > 0.5f && fitW < 1e6f && totalW > fitW )
				shrink = MathF.Min( shrink, fitW / totalW );
			if ( fitH > 0.5f && fitH < 1e6f && totalH > fitH )
				shrink = MathF.Min( shrink, fitH / totalH );
			if ( shrink < 0.999f )
			{
				size *= shrink;
				totalW *= shrink;
				kerning *= shrink;
			}
		}

		// Horizontal alignment from textAlign float in [0..1] (job.Words[11]: 0=Left, 0.5=Center, 1=Right).
		var align = job.Words.Length > 11 ? Math.Clamp( s.F( job.Words[11] ), 0f, 1f ) : 0f;
		var pen = rect.Left + (rect.Width - totalW) * align;
		var baseline = rect.Top + font.Ascent * size + baselineShift * size;
		var drawnEm = size * ApexRuiRenderer.PixelScale;
		var pixelsPerEm = EmSteps.FirstOrDefault( step => step >= drawnEm, EmSteps[^1] );
		var drawShadow = shadowAlpha > 0.02f && (MathF.Abs( shadowOff.x ) > 0.05f || MathF.Abs( shadowOff.y ) > 0.05f);
		var shadowCol = new Color( 0f, 0f, 0f, color.a * shadowAlpha );

		foreach ( var c in text )
		{
			if ( Get( font, c, pixelsPerEm ) is not { } entry ) { pen += 0.45f * size * stretch + kerning; continue; }
			var (texture, glyph) = entry;
			if ( texture is not null )
			{
				var box = glyph.Box;
				var gr = new Rect( pen + box.x * size * stretch, baseline + box.y * size, (box.z - box.x) * size * stretch, (box.w - box.y) * size );
				if ( drawShadow )
					painter.Texture( texture, new Rect( gr.Left + shadowOff.x, gr.Top + shadowOff.y, gr.Width, gr.Height ), shadowCol );
				painter.Texture( texture, gr, color );
			}
			pen += glyph.Advance * size * stretch + kerning;
		}
	}

	/// <summary>
	/// Draws a crisp string using Apex Legends' real <c>font</c> v12 SDF glyph atlas (used by world arena banners
	/// and in-world display screens). Automatically scales down to fit <paramref name="rect"/> width.
	/// </summary>
	internal static void DrawString( Painter painter, string text, Rect rect, float size, Color color,
		int align = 1, int fontId = 1, float stretch = 1f, float kerning = 0f, float shadowAlpha = 0.65f, float shadowOffsetPx = 3f )
	{
		if ( string.IsNullOrEmpty( text ) || color.a <= 0.002f )
			return;
		var assets = ApexRuiImages.Mount();
		var font = assets?.GetRuiFont( fontId ) ?? assets?.GetRuiFont( 0 );
		if ( font is null )
			return;

		var totalW = 0f;
		foreach ( var c in text )
			totalW += (font.Find( c )?.Advance ?? 0.45f) * size * stretch + kerning;
		if ( totalW > rect.Width && rect.Width > 1f )
		{
			var shrink = rect.Width / totalW;
			size *= shrink;
			totalW *= shrink;
			kerning *= shrink;
		}
		var totalH = (font.Ascent + font.Descent) * size;
		if ( totalH > rect.Height && rect.Height > 1f )
		{
			var shrink = rect.Height / totalH;
			size *= shrink;
			totalW *= shrink;
			kerning *= shrink;
			totalH *= shrink;
		}

		var pen = align switch
		{
			1 => rect.Left + (rect.Width - totalW) * 0.5f,
			2 => rect.Right - totalW,
			_ => rect.Left,
		};
		var baseline = rect.Top + (rect.Height - totalH) * 0.5f + font.Ascent * size;
		var pixelsPerEm = EmSteps.FirstOrDefault( step => step >= size, EmSteps[^1] );
		var drawShadow = shadowAlpha > 0.02f && shadowOffsetPx > 0.1f;
		var shadowCol = new Color( 0f, 0f, 0f, color.a * shadowAlpha );

		foreach ( var c in text )
		{
			if ( Get( font, c, pixelsPerEm ) is not { } entry )
			{
				pen += 0.45f * size * stretch + kerning;
				continue;
			}
			var (texture, glyph) = entry;
			if ( texture is not null )
			{
				var box = glyph.Box;
				var gr = new Rect( pen + box.x * size * stretch, baseline + box.y * size, (box.z - box.x) * size * stretch, (box.w - box.y) * size );
				if ( drawShadow )
					painter.Texture( texture, new Rect( gr.Left + shadowOffsetPx, gr.Top + shadowOffsetPx, gr.Width, gr.Height ), shadowCol );
				painter.Texture( texture, gr, color );
			}
			pen += glyph.Advance * size * stretch + kerning;
		}
	}

	private static (Texture, ApexRuiFont.Glyph)? Get( ApexRuiFont font, int codepoint, int pixelsPerEm )
	{
		if ( Glyphs.TryGetValue( (font.Id, codepoint, pixelsPerEm), out var cached ) ) return cached;
		if ( font.Find( codepoint ) is not { } glyph ) return null;
		var texture = Bake( font, glyph, pixelsPerEm );
		Glyphs[(font.Id, codepoint, pixelsPerEm)] = (texture, glyph);
		return (texture, glyph);
	}

	private static Texture Bake( ApexRuiFont font, ApexRuiFont.Glyph glyph, int pixelsPerEm )
	{
		// In Respawn's font v12 SDF atlas, the zero-distance glyph contour sits at 0.75 (192/255),
		// reserving 0.0..0.75 for drop-shadows and outlines!
		const float Edge = 0.75f;
		var perEm = font.UvPerEm * new Vector2( font.AtlasWidth, font.AtlasHeight );
		var origin = glyph.Origin * new Vector2( font.AtlasWidth, font.AtlasHeight );
		var min = origin + new Vector2( glyph.Box.x, glyph.Box.y ) * perEm;
		var max = origin + new Vector2( glyph.Box.z, glyph.Box.w ) * perEm;
		var step = perEm / pixelsPerEm;
		int width = Math.Max( 1, (int)MathF.Ceiling( (max.x - min.x) / MathF.Max( step.x, 1e-4f ) ) );
		int height = Math.Max( 1, (int)MathF.Ceiling( (max.y - min.y) / MathF.Max( step.y, 1e-4f ) ) );
		if ( width > 1024 || height > 1024 ) return null;

		var rgba = new byte[width * height * 4];
		float Sample( float x, float y )
		{
			x -= 0.5f; y -= 0.5f;
			int x0 = (int)MathF.Floor( x ), y0 = (int)MathF.Floor( y );
			float fx = x - x0, fy = y - y0;
			float T( int xi, int yi ) => xi < 0 || yi < 0 || xi >= font.AtlasWidth || yi >= font.AtlasHeight ? 0f : font.Atlas[yi * font.AtlasWidth + xi] / 255f;
			return MathX.Lerp( MathX.Lerp( T( x0, y0 ), T( x0 + 1, y0 ), fx ), MathX.Lerp( T( x0, y0 + 1 ), T( x0 + 1, y0 + 1 ), fx ), fy );
		}
		for ( var y = 0; y < height; y++ )
		{
			for ( var x = 0; x < width; x++ )
			{
				var sx = min.x + (x + 0.5f) * step.x;
				var sy = min.y + (y + 0.5f) * step.y;
				var d = Sample( sx, sy );
				var dx = Sample( sx + step.x * 0.5f, sy ) - Sample( sx - step.x * 0.5f, sy );
				var dy = Sample( sx, sy + step.y * 0.5f ) - Sample( sx, sy - step.y * 0.5f );
				var gradient = MathF.Max( MathF.Sqrt( dx * dx + dy * dy ), 0.012f );
				var t = Math.Clamp( (d - Edge) / gradient + 0.5f, 0f, 1f );
				t = t * t * (3f - 2f * t);
				var o = (y * width + x) * 4;
				rgba[o] = rgba[o + 1] = rgba[o + 2] = 255;
				rgba[o + 3] = (byte)(t * 255f);
			}
		}
		return Texture.Create( width, height ).WithData( rgba ).Finish();
	}
}
