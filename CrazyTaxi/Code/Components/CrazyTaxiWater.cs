using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// What water does when something's in it: a splash going in, another coming out, and while it moves a rush of water and
/// spray (FUN_0050B550, FUN_0050B320, FUN_0050ACF0). In the game that's only the taxi's four wheels; here it's anyone and
/// anything loose, one wheel's worth each. Water is ground of kind 5 (fountains, ponds, the shallows) and, where the bed
/// lies lower, everything under the stage's level.
/// </summary>
public sealed class CrazyTaxiWater : Component
{
	[Property] public int Stage { get; set; }
	[Property] public int Challenge { get; set; } = -1;

	const float TickLength = 1 / 60f, Tick = Conv.Scale * 60;
	const uint In = 0x000CA9, Out = 0x010CA9, Rush = 0x020CA9;
	/// <summary>Ground under shallow water, and the bed of deep water.</summary>
	const int Shallow = 5, Bed = 14;
	/// <summary>How fast something has to go for water to spray, in units a tick (0x005A0798), and to splash in full.</summary>
	const float Moving = 0.4f, Full = 2;
	/// <summary>The spray's model, from common polDC0, and the most of them there are.</summary>
	const uint Spray = 0x0C462A78;
	const int Most = 200;

	sealed class Wader
	{
		public bool Wet;
		public TimeSince Splashed = 10;
		public float Volume, Owed;
		public readonly Effects.Loop Rush = new( CrazyTaxiWater.Rush );
	}

	sealed class Drop
	{
		public Vector3 At, Velocity;
		public float Size;
		public int Left = 20;
		public SceneObject Object;
	}

	readonly Dictionary<Rigidbody, Wader> _waders = new();
	readonly List<Drop> _drops = new();
	CrazyTaxiMount _mount;
	Ground _ground;
	float _level, _owed;

	/// <summary>How much spray there is now.</summary>
	public int Count => _drops.Count;

	protected override void OnDisabled()
	{
		foreach ( var wader in _waders.Values ) wader.Rush.Stop();
		foreach ( var drop in _drops ) drop.Object.Delete();
		_waders.Clear();
		_drops.Clear();
		_ground = null;
	}

	protected override void OnFixedUpdate()
	{
		if ( _ground is null )
		{
			if ( CrazyTaxiMount.Current is not { } mount ) return;
			_mount = mount;
			_ground = new Ground( mount.Exe, mount.ColFile( Stage ), Challenge );
			_level = mount.Exe.WaterLevel( Stage, Challenge );
		}
		foreach ( var body in Scene.GetAllComponents<Rigidbody>() ) if ( body.PhysicsBody.IsValid() ) Wade( body );
		foreach ( var body in _waders.Keys.Where( b => !b.IsValid() || !b.Active ).ToList() )
		{
			_waders[body].Rush.Stop();
			_waders.Remove( body );
		}
	}

	void Wade( Rigidbody body )
	{
		bool known = _waders.TryGetValue( body, out var wader );
		if ( body.Sleeping )
		{
			if ( known ) wader.Rush.Stop();
			return;
		}
		var bounds = body.PhysicsBody.GetBounds();
		var (low, high) = (bounds.Mins.z / Conv.Scale, bounds.Maxs.z / Conv.Scale);
		var foot = Conv.Game( bounds.Center ).WithY( low );
		var ground = _ground.Under( foot );
		// In the shallows by touching the ground, in the deep by being under the level
		bool deep = ground.Surface is Shallow or Bed && ground.Height < _level && low < _level;
		bool wet = deep || ground.Surface == Shallow && low < ground.Height + 1;
		float surface = deep ? _level : ground.Height;
		if ( !known ) _waders[body] = wader = new() { Wet = wet };

		var speed = body.Velocity / Tick;
		if ( wet != wader.Wet )
		{
			wader.Wet = wet;
			Splash( wader, wet ? In : Out, Conv.Position( wet ? foot.WithY( surface ) : foot ), speed.Length );
			// All four wheels'
			if ( wet && speed.Length > Moving ) for ( int i = 0; i < 4; i++ ) Throw( foot.WithY( surface ), speed );
		}
		// Not once it's gone under
		if ( !wet || high < surface || speed.Length <= Moving )
		{
			wader.Rush.Stop();
			wader.Owed = 0;
			return;
		}
		wader.Rush.From( Scene, Conv.Position( foot.WithY( surface ) ), MathF.Min( speed.Length / Full, 1 ) );
		for ( wader.Owed += Time.Delta; wader.Owed >= TickLength; wader.Owed -= TickLength ) Throw( foot.WithY( surface ), speed );
	}

	/// <summary>As loud as it's hard, like the props' knocks; the game's are all the same.</summary>
	void Splash( Wader wader, uint sound, Vector3 at, float speed )
	{
		float volume = MathF.Min( speed / Full, 1 );
		if ( volume < 0.05f || wader.Splashed < 0.3f && volume <= wader.Volume ) return;
		(wader.Splashed, wader.Volume) = (0, volume);
		Effects.Play( Scene, sound, at, volume: volume );
	}

	/// <summary>Throws up some spray. The speed is the engine's way round, in units a tick.</summary>
	void Throw( Vector3 at, Vector3 speed )
	{
		if ( _drops.Count >= Most || Scene.Camera is not { } camera || Conv.Game( camera.WorldPosition ).Distance( at ) > Effects.Usual ) return;
		float Any() => Game.Random.Float( 0, 1 );
		_drops.Add( new()
		{
			At = Conv.Position( at ),
			Size = 0.2f + 0.2f * Any(),
			Velocity = new Vector3( speed.x + Any() - 0.5f, speed.y + Any() - 0.5f, MathF.Max( speed.z, 0 ) + (speed.Length - Moving) * 0.1f + 0.3f + Any() ),
			Object = new SceneObject( Scene.SceneWorld, _mount.LoadAt( Spray, Stage ) ),
		} );
	}

	protected override void OnUpdate()
	{
		if ( _drops.Count == 0 ) return;
		for ( _owed = MathF.Min( _owed + Time.Delta, 4 * TickLength ); _owed >= TickLength; _owed -= TickLength )
			foreach ( var drop in _drops )
			{
				drop.Left--;
				drop.At += drop.Velocity * Conv.Scale;
				drop.Velocity = drop.Velocity * 0.95f + Vector3.Down / 6;
				drop.Size += 0.08f;
			}
		foreach ( var drop in _drops ) if ( drop.Left <= 0 ) drop.Object.Delete();
		_drops.RemoveAll( d => d.Left <= 0 );
		if ( Scene.Camera is not { } camera ) return;
		foreach ( var drop in _drops )
		{
			// Turned to the viewer, and drawn 4 units nearer at the size it was (FUN_0050A870)
			var away = drop.At - camera.WorldPosition;
			float nearer = 1 - 4 * Conv.Scale / MathF.Max( Vector3.Dot( away, camera.WorldRotation.Forward ), 0.01f );
			drop.Object.RenderingEnabled = nearer > 0;
			drop.Object.Transform = new Transform( camera.WorldPosition + away * nearer, camera.WorldRotation, drop.Size * nearer );
			drop.Object.ColorTint = Color.White.WithAlpha( MathF.Min( drop.Left / 10f, 1 ) );
		}
	}
}
