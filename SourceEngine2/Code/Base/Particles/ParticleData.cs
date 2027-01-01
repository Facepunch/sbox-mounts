using Sandbox;
using SourceEngine2.Formats;
using System;
using System.Collections.Generic;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

static class ParticleData
{
	public static IEnumerable<KV> Entries( this KV data, string key )
	{
		foreach ( var item in data.Items( key ) )
			if ( item is KV entry && !entry.Flag( "m_bDisableOperator" ) && entry.GetValueOrDefault( "m_nOpEndCapState" ) is not (1 or 1L or "PARTICLE_ENDCAP_ENDCAP_ON") ) yield return entry;
	}

	public static string Text( this KV data, string key ) => data?.GetValueOrDefault( key ) as string;
	public static KV Input( this KV data, string key ) => data?.GetValueOrDefault( key ) as KV;
	public static bool Flag( this KV data, string key, bool fallback = false ) => data?.GetValueOrDefault( key ) as bool? ?? fallback;
	public static int Index( this KV data, string key, int fallback = 0 ) => (int)data.Number( key, fallback );

	public static float Number( this KV data, string key, float fallback = 0 ) => data?.GetValueOrDefault( key ) switch
	{
		null => fallback,
		// CS2 numbers detail tiers from lowest to highest. LOD0 suppresses some emitters entirely.
		KV input when input.Text( "m_nType" ) == "PF_TYPE_PARTICLE_DETAIL_LEVEL" => input.Number( "m_flLOD3", input.Number( "m_flLiteralValue", fallback ) ),
		KV input when input.Text( "m_nType" ) is "PF_TYPE_RANDOM_UNIFORM" or "PF_TYPE_RANDOM_BIASED" =>
			(input.Number( "m_flRandomMin" ) + input.Number( "m_flRandomMax", 1 )) * 0.5f,
		KV input => input.Number( "m_flLiteralValue", fallback ),
		var value => Convert.ToSingle( value )
	};

	public static Vector3 Vector( this KV data, string key, Vector3 fallback = default )
	{
		if ( data.Input( key ) is { } input )
			return input.Text( "m_nType" ) == "PVEC_TYPE_LITERAL_COLOR" ?
				input.Vector( "m_LiteralColor", Vector3.One * 255 ) / 255 : input.Vector( "m_vLiteralValue", fallback );

		var v = data.Items( key );
		return v.Length < 3 ? fallback : new( Convert.ToSingle( v[0] ), Convert.ToSingle( v[1] ), Convert.ToSingle( v[2] ) );
	}

	public static Color Tint( this KV data, string key, Color fallback )
	{
		if ( data.Items( key ).Length < 3 ) return fallback;
		var rgb = data.Vector( key ) / 255;
		return new( rgb.x, rgb.y, rgb.z );
	}

	public static ParticleFloat Range( float a, float b ) => a == b ? a : new ParticleFloat( a, b );

	// Bake the older exponent-based distribution once and sample by particle seed.
	public static ParticleFloat RandomRange( float min, float max, float exponent, bool flip = false )
	{
		if ( !flip && (exponent == 1 || min == max) ) return Range( min, max );
		if ( flip && min == 0 && exponent == 1 ) return Range( -max, max );

		var steps = exponent == 1 || min == max ? 1 : 16;
		var start = flip ? steps + 1 : 0;
		var frames = new Curve.Frame[start + steps + 1];
		for ( int i = 0; i <= steps; i++ )
		{
			var t = (float)i / steps;
			var value = float.Lerp( min, max, MathF.Pow( t, Math.Max( 0, exponent ) ) );
			var time = flip ? 0.5f * (1 + t) : t;
			frames[start + i] = new Curve.Frame( time, value ) { Mode = Curve.HandleMode.Linear };
			if ( flip )
				frames[steps - i] = new Curve.Frame( i == 0 ? MathF.BitDecrement( 0.5f ) : 1 - time, -value ) { Mode = Curve.HandleMode.Linear };
		}
		return new ParticleFloat { Type = ParticleFloat.ValueType.Curve, Evaluation = ParticleFloat.EvaluationType.Seed, CurveA = new Curve( frames ) };
	}

	public static ParticleVector3 Range( Vector3 a, Vector3 b ) => new()
	{
		X = Range( a.x, b.x ), Y = Range( a.y, b.y ), Z = Range( a.z, b.z )
	};

	public static ParticleFloat OverLife( Curve curve ) => new()
	{
		Type = ParticleFloat.ValueType.Curve,
		Evaluation = ParticleFloat.EvaluationType.Life,
		CurveA = curve
	};

	public static ParticleFloat Value( this KV data, string key, float fallback = 0, float scale = 1 )
	{
		var input = data.Input( key );
		switch ( input.Text( "m_nType" ) )
		{
			case "PF_TYPE_RANDOM_UNIFORM":
			case "PF_TYPE_RANDOM_BIASED":
				var min = input.Number( "m_flRandomMin" ) * scale;
				var max = input.Number( "m_flRandomMax", 1 ) * scale;
				if ( input.Text( "m_nType" ) == "PF_TYPE_RANDOM_BIASED" )
					return new ParticleFloat
					{
						Type = ParticleFloat.ValueType.Curve,
						Evaluation = ParticleFloat.EvaluationType.Seed,
						CurveA = Interpolate( min, max, (1 + input.Number( "m_flBiasParameter" )) * 0.5f )
					};
				return Range( min, max );
			case "PF_TYPE_PARTICLE_AGE_NORMALIZED":
				if ( input.Text( "m_nMapType" ) == "PF_MAP_TYPE_CURVE" )
				{
					var spline = Spline( input, scale );
					if ( spline.Length > 0 ) return OverLife( spline );
				}
				var curve = Interpolate( input.Number( "m_flOutput0" ) * scale, input.Number( "m_flOutput1", 1 ) * scale,
					(1 + input.Number( "m_flBiasParameter" )) * 0.5f );
				curve.TimeRange = new( input.Number( "m_flInput0" ), input.Number( "m_flInput1", 1 ) );
				return OverLife( curve );
			default: return data.Number( key, fallback ) * scale;
		}
	}

	public static Curve Spline( KV input, float scale, float duration = 1 )
	{
		var frames = new List<Curve.Frame>();
		foreach ( var point in input.Input( "m_Curve" ).Entries( "m_spline" ) )
			frames.Add( new Curve.Frame( point.Number( "x" ) / duration, point.Number( "y" ) * scale,
				-point.Number( "m_flSlopeIncoming" ) * scale * duration, point.Number( "m_flSlopeOutgoing" ) * scale * duration ) );
		return new Curve( frames );
	}

	/// <summary>Several operators can scale the same value, each over its own part of the lifetime.</summary>
	public static Curve Product( Curve a, Curve b )
	{
		const int steps = 32;
		var frames = new Curve.Frame[steps + 1];
		for ( int i = 0; i <= steps; i++ )
		{
			var t = (float)i / steps;
			frames[i] = new Curve.Frame( t, a.Evaluate( t ) * b.Evaluate( t ) ) { Mode = Curve.HandleMode.Linear };
		}
		return new Curve( frames );
	}

	public static Curve Interpolate( float start, float end, float bias, bool ease = false )
	{
		if ( ease || bias is 0 or 0.5f )
		{
			var mode = ease ? Curve.HandleMode.Flat : Curve.HandleMode.Linear;
			return new Curve( new Curve.Frame( 0, start ) { Mode = mode }, new Curve.Frame( 1, end ) { Mode = mode } );
		}
		if ( bias >= 1 || bias < 0 ) return bias >= 1 ? end : start;

		// Space Hermite knots geometrically in the denominator of the bias function
		// so even steep curves keep their precision near the endpoints.
		double k = (1.0 - bias) / bias;
		int segments = Math.Max( 1, (int)Math.Ceiling( Math.Abs( Math.Log( k ) ) / Math.Log( 1.25 ) ) );
		var frames = new Curve.Frame[segments + 1];
		for ( int i = 0; i <= segments; i++ )
		{
			double den = Math.Pow( k, 1.0 - (double)i / segments );
			double t = (den - k) / (1 - k);
			float slope = (float)((end - start) * k / (den * den));
			frames[i] = new Curve.Frame( (float)t, (float)(start + (end - start) * t / den), -slope, slope );
		}
		return new Curve( frames );
	}
}
