// Car setup data (`data/*.ini` + LUTs, packed in data.acd or loose in data/):
// the numbers AC's physics uses, reduced to what a drivable s&box vehicle needs.

#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace AssettoCorsa;

public sealed class CarData
{
	public float Mass = 1200f;
	/// <summary>Road-wheel steering lock from center, degrees (STEER_LOCK / STEER_RATIO).</summary>
	public float SteerLockDeg = 15f;
	public string Traction = "RWD";
	public float[] GearRatios = { 2.5f, 2.0f, 1.5f, 1.0f, 0.8f };
	public float ReverseRatio = -3f;
	public float FinalRatio = 4f;
	public float IdleRpm = 1000f;
	public float LimiterRpm = 7000f;
	public List<(float Rpm, float TorqueNm)> PowerCurve = new();
	public float BrakeMaxTorque = 4000f;
	public float BrakeFrontShare = 0.6f;
	public float HandbrakeTorque;
	public float TyreRadiusFront = 0.33f;
	public float TyreRadiusRear = 0.33f;
	public float TyreWidthFront = 0.3f;
	public float TyreWidthRear = 0.3f;
	public float GripFront = 1.3f;
	public float GripRear = 1.3f;
	public float HubMassFront = 20f;
	public float HubMassRear = 20f;
	public float SuspensionTravelFront = 0.05f;
	public float SuspensionTravelRear = 0.05f;
	public float SpringRateFront = 100000f;
	public float SpringRateRear = 100000f;
	/// <summary>Front axle weight fraction (`suspensions.ini [BASIC] CG_LOCATION`).</summary>
	public float CgLocation = 0.5f;
	/// <summary>Wheel-centre offset from CG on Y in metres (`suspensions.ini [FRONT]/[REAR] BASEY`); negative = wheel centre below CG.</summary>
	public float BaseYFront = -0.07f;
	public float BaseYRear = -0.07f;
	/// <summary>Driver eye position in AC coordinates (metres), when present.</summary>
	public float[] DriverEyes;

	public float TorqueAt( float rpm )
	{
		if ( PowerCurve.Count == 0 ) return 300f;
		if ( rpm <= PowerCurve[0].Rpm ) return PowerCurve[0].TorqueNm;
		for ( int i = 1; i < PowerCurve.Count; i++ )
		{
			if ( rpm <= PowerCurve[i].Rpm )
			{
				var (r0, t0) = PowerCurve[i - 1];
				var (r1, t1) = PowerCurve[i];
				var f = r1 > r0 ? (rpm - r0) / (r1 - r0) : 0f;
				return t0 + (t1 - t0) * f;
			}
		}
		return PowerCurve[^1].TorqueNm;
	}
}

public static class CarDataParser
{
	sealed class Ini
	{
		readonly Dictionary<string, Dictionary<string, string>> sections = new( StringComparer.OrdinalIgnoreCase );

		public Ini( byte[] bytes )
		{
			if ( bytes is null ) return;
			var text = Encoding.UTF8.GetString( bytes );
			string section = null;
			foreach ( var rawLine in text.Split( '\n' ) )
			{
				var line = rawLine;
				var comment = line.IndexOf( ';' );
				if ( comment >= 0 ) line = line[..comment];
				line = line.Trim();
				if ( line.Length == 0 ) continue;
				if ( line.StartsWith( "[" ) && line.EndsWith( "]" ) )
				{
					section = line[1..^1].Trim();
					if ( !sections.ContainsKey( section ) )
						sections[section] = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
					continue;
				}
				var eq = line.IndexOf( '=' );
				if ( eq < 0 || section is null ) continue;
				var key = line[..eq].Trim();
				if ( !sections[section].ContainsKey( key ) )
					sections[section][key] = line[(eq + 1)..].Trim();
			}
		}

		public string GetString( string section, string key, string fallback = null ) =>
			sections.TryGetValue( section, out var s ) && s.TryGetValue( key, out var v) ? v : fallback;

		public float GetFloat( string section, string key, float fallback )
		{
			var v = GetString( section, key );
			return v is not null && float.TryParse( v, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) ? f : fallback;
		}

		public float[] GetVec3( string section, string key )
		{
			var v = GetString( section, key );
			if ( v is null ) return null;
			var parts = v.Split( ',' );
			var outp = new float[3];
			for ( int i = 0; i < 3 && i < parts.Length; i++ )
				float.TryParse( parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out outp[i] );
			return outp;
		}
	}

	static List<(float, float)> ParseLut( byte[] bytes )
	{
		var points = new List<(float, float)>();
		if ( bytes is null ) return points;
		foreach ( var rawLine in Encoding.UTF8.GetString( bytes ).Split( '\n' ) )
		{
			var line = rawLine.Trim().TrimEnd( '\r' );
			if ( line.Length == 0 ) continue;
			var parts = line.Split( '|' );
			if ( parts.Length != 2 ) continue;
			if ( float.TryParse( parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a )
				&& float.TryParse( parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b ) )
				points.Add( (a, b) );
		}
		return points;
	}

	public static CarData Parse( IReadOnlyDictionary<string, byte[]> files )
	{
		byte[] Get( string name ) => files.TryGetValue( name, out var b) ? b : null;

		var data = new CarData();

		var car = new Ini( Get( "car.ini" ) );
		data.Mass = car.GetFloat( "BASIC", "TOTALMASS", car.GetFloat( "BASIC", "TOTAL_MASS", data.Mass ) );
		var steerLock = car.GetFloat( "CONTROLS", "STEER_LOCK", 0f );
		var steerRatio = car.GetFloat( "CONTROLS", "STEER_RATIO", 0f );
		if ( steerLock > 0f )
			data.SteerLockDeg = steerRatio > 0f ? steerLock / steerRatio : steerLock;
		data.DriverEyes = car.GetVec3( "GRAPHICS", "DRIVEREYES" );

		var drivetrain = new Ini( Get( "drivetrain.ini" ) );
		data.Traction = drivetrain.GetString( "TRACTION", "TYPE", data.Traction ) ?? data.Traction;
		var count = (int)drivetrain.GetFloat( "GEARS", "COUNT", data.GearRatios.Length );
		if ( count > 0 )
		{
			var gears = new float[count];
			for ( int i = 0; i < count; i++ )
				gears[i] = drivetrain.GetFloat( "GEARS", $"GEAR_{i + 1}", i == 0 ? 2.5f : gears[i - 1] * 0.8f );
			data.GearRatios = gears;
		}
		data.ReverseRatio = -MathF.Abs( drivetrain.GetFloat( "GEARS", "GEAR_R", MathF.Abs( data.ReverseRatio ) ) );
		data.FinalRatio = drivetrain.GetFloat( "GEARS", "FINAL", data.FinalRatio );

		var engine = new Ini( Get( "engine.ini" ) );
		data.IdleRpm = engine.GetFloat( "ENGINE_DATA", "MINIMUM", data.IdleRpm );
		data.LimiterRpm = engine.GetFloat( "ENGINE_DATA", "LIMITER", data.LimiterRpm );
		var powerFile = engine.GetString( "HEADER", "POWER_CURVE", "power.lut" );
		data.PowerCurve = ParseLut( powerFile is null ? null : Get( powerFile ) );

		var brakes = new Ini( Get( "brakes.ini" ) );
		data.BrakeMaxTorque = brakes.GetFloat( "DATA", "MAX_TORQUE", data.BrakeMaxTorque );
		data.BrakeFrontShare = brakes.GetFloat( "DATA", "FRONT_SHARE", data.BrakeFrontShare );
		data.HandbrakeTorque = brakes.GetFloat( "DATA", "HANDBRAKE_TORQUE", 0f );

		var tyres = new Ini( Get( "tyres.ini" ) );
		data.TyreRadiusFront = tyres.GetFloat( "FRONT", "RADIUS", data.TyreRadiusFront );
		data.TyreRadiusRear = tyres.GetFloat( "REAR", "RADIUS", data.TyreRadiusRear );
		data.TyreWidthFront = tyres.GetFloat( "FRONT", "WIDTH", data.TyreWidthFront );
		data.TyreWidthRear = tyres.GetFloat( "REAR", "WIDTH", data.TyreWidthRear );
		data.GripFront = (tyres.GetFloat( "FRONT", "DY0", data.GripFront ) + tyres.GetFloat( "FRONT", "DX0", data.GripFront )) / 2f;
		data.GripRear = (tyres.GetFloat( "REAR", "DY0", data.GripRear ) + tyres.GetFloat( "REAR", "DX0", data.GripRear )) / 2f;

		var susp = new Ini( Get( "suspensions.ini" ) );
		data.HubMassFront = susp.GetFloat( "FRONT", "HUB_MASS", data.HubMassFront );
		data.HubMassRear = susp.GetFloat( "REAR", "HUB_MASS", data.HubMassRear );
		data.SpringRateFront = susp.GetFloat( "FRONT", "SPRING_RATE", data.SpringRateFront );
		data.SpringRateRear = susp.GetFloat( "REAR", "SPRING_RATE", data.SpringRateRear );
		data.SuspensionTravelFront = susp.GetFloat( "FRONT", "PACKER_RANGE", data.SuspensionTravelFront );
		data.SuspensionTravelRear = susp.GetFloat( "REAR", "PACKER_RANGE", data.SuspensionTravelRear );
		data.CgLocation = susp.GetFloat( "BASIC", "CG_LOCATION", data.CgLocation );
		data.BaseYFront = susp.GetFloat( "FRONT", "BASEY", data.BaseYFront );
		data.BaseYRear = susp.GetFloat( "REAR", "BASEY", data.BaseYRear );

		return data;
	}
}
