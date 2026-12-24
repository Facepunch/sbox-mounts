using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// Cars running a closed track to a timetable: the Arcade's cable cars and the Original's trains. The whole lap is worked
/// out beforehand (where the track is at each key, and when its first car is there), so every player sees the same thing
/// from the scene's clock alone.
/// </summary>
public sealed class CrazyTaxiRailway : Component, Component.ExecuteInEditor
{
	/// <summary>One car: which object, how far round the lap (0-1) it starts, and how far behind that it's coupled.</summary>
	public struct Car
	{
		[Property] public GameObject Body { get; set; }
		[Property] public float Phase { get; set; }
		[Property] public float Behind { get; set; }
	}

	/// <summary>A sound the first car makes at a moment of the lap.</summary>
	public struct Cue
	{
		[Property] public float Time { get; set; }
		[Property] public uint Sound { get; set; }
	}

	/// <summary>Brakes and doors.</summary>
	[Property] public List<Cue> Cues { get; set; } = new();
	/// <summary>What it sounds like running, by the nearest car.</summary>
	[Property] public uint Rolling { get; set; }
	/// <summary>Heard standing as well.</summary>
	[Property] public bool Always { get; set; }
	/// <summary>When the first car comes near, or leaves.</summary>
	[Property] public uint Horn { get; set; }
	/// <summary>Rung in turn, each car's every 128 ticks.</summary>
	[Property] public List<uint> Bells { get; set; } = new();
	/// <summary>Only heard running from under the ground, as this knows.</summary>
	[Property] public CrazyTaxiSight Below { get; set; }

	[Property] public List<Vector3> Points { get; set; } = new();
	[Property] public List<Rotation> Rotations { get; set; } = new();
	/// <summary>Seconds into the lap at each key. A key repeated with a later time is a stop.</summary>
	[Property] public List<float> Times { get; set; } = new();
	[Property] public List<Car> Cars { get; set; } = new();

	float[] _along;
	Vector3[] _was;
	float _time;
	int _rung;
	bool _near;
	Effects.Loop _rolling;

	protected override void OnDisabled()
	{
		_rolling?.Stop();
		_rolling = null;
		_was = null;
	}

	/// <summary>
	/// Heard within 800 units: trains running at over 0.694 units a tick (0x005A0A48), with a horn as the first car does, and
	/// what it does at a station (FUN_00506440, FUN_00509150, FUN_00507310); cable cars all the time, and their bells
	/// (FUN_00506B40, FUN_00507720).
	/// </summary>
	void Sounds( float time )
	{
		if ( Scene.IsEditor || Scene.Camera is not { } camera || Cars.Count == 0 || !Cars[0].Body.IsValid() ) return;
		var ear = camera.WorldPosition;
		int rung = (int)(Time.Now * 60) >> 7;
		if ( _was is not null && _was.Length == Cars.Count )
		{
			float reach = Effects.Usual * Conv.Scale, best = reach;
			Vector3? nearest = null;
			bool near = false;
			for ( int i = 0; i < _was.Length; i++ )
			{
				if ( !Cars[i].Body.IsValid() ) continue;
				var at = Cars[i].Body.WorldPosition;
				float far = at.Distance( ear );
				if ( far >= reach ) continue;
				if ( rung != _rung && Bells.Count > 0 ) Effects.Play( Scene, Bells[rung % Bells.Count], at );
				if ( !Always && at.Distance( _was[i] ) <= 0.6944444f * 60 * Conv.Scale * Time.Delta || Below.IsValid() && !Below.Underground ) continue;
				if ( i == 0 ) near = true;
				if ( far < best ) (best, nearest) = (far, at);
			}
			if ( near && !_near && Horn != 0 ) Effects.Play( Scene, Horn, Cars[0].Body.WorldPosition );
			_near = near;
			if ( Rolling != 0 ) (_rolling ??= new( Rolling )).From( Scene, nearest );
			foreach ( var cue in Cues )
				if ( time >= _time ? cue.Time > _time && cue.Time <= time : cue.Time > _time || cue.Time <= time ) Effects.Play( Scene, cue.Sound, Cars[0].Body.WorldPosition );
		}
		else _was = new Vector3[Cars.Count];
		for ( int i = 0; i < _was.Length; i++ ) if ( Cars[i].Body.IsValid() ) _was[i] = Cars[i].Body.WorldPosition;
		(_time, _rung) = (time, rung);
	}

	protected override void OnUpdate()
	{
		if ( Points.Count < 2 || Times.Count != Points.Count || Rotations.Count != Points.Count ) return;
		if ( _along is null || _along.Length != Points.Count )
		{
			_along = new float[Points.Count];
			for ( int i = 1; i < _along.Length; i++ ) _along[i] = _along[i - 1] + Points[i].Distance( Points[i - 1] );
		}
		float lap = Times[^1], length = _along[^1];
		foreach ( var car in Cars )
		{
			if ( !car.Body.IsValid() ) continue;
			float time = (Time.Now + car.Phase * lap) % lap;
			int k = Find( Times, time );
			float at = _along[k].LerpTo( _along[k + 1], Fraction( Times[k], Times[k + 1], time ) );
			if ( car.Behind > 0 )
			{
				at = (at - car.Behind + length) % length;
				k = Find( _along, at );
			}
			float f = Points[k] == Points[k + 1] ? Fraction( Times[k], Times[k + 1], time ) : Fraction( _along[k], _along[k + 1], at );
			car.Body.WorldPosition = Vector3.Lerp( Points[k], Points[k + 1], f );
			car.Body.WorldRotation = Rotation.Slerp( Rotations[k], Rotations[k + 1], f );
		}
		Sounds( Time.Now % lap );
	}

	static float Fraction( float a, float b, float t ) => b - a < 1e-5f ? 0 : ((t - a) / (b - a)).Clamp( 0, 1 );

	/// <summary>The last key at or before a value, never the very last.</summary>
	static int Find( IReadOnlyList<float> keys, float value )
	{
		int low = 0, high = keys.Count - 1;
		while ( high - low > 1 )
		{
			int mid = (low + high) / 2;
			if ( keys[mid] <= value ) low = mid; else high = mid;
		}
		return low;
	}
}
