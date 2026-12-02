using System;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class RailgunEffect : Component
{
	const string BeamMaterial = "effects/jb/railgun/railgun_beam_core";
	const float CoreDelay = 0.1f;
	const float CoreLife = 0.75f;
	const float SpiralLife = 0.5f;
	const float SpiralSpeed = 5000;
	const float SpiralStep = SpiralSpeed / 512;
	static readonly Color CoreTint = new Color32( 255, 92, 161, 255 );
	static readonly Color SpiralTint = new Color32( 232, 44, 123, 255 );

	LineRenderer _core;
	LineRenderer _spiral;
	Vector3 _start;
	Vector3 _end;
	Rotation _direction;
	float _length;
	TimeSince _age;

	internal static void Create( Vector3 start, Vector3 end )
	{
		var travel = end - start;
		if ( Application.IsDedicatedServer || travel.LengthSquared <= 0 ) return;

		var direction = Rotation.LookAt( travel.Normal );
		var muzzle = new Transform( start, direction );
		MountedEffects.Spawn( "jb_railgun_muzzleflash_glow1", muzzle, Mount.GameId );
		MountedEffects.Spawn( "jb_railgun_muzzleflash_glow2", muzzle, Mount.GameId );
		MountedEffects.Spawn( "jb_railgun_muzzleflash_glow2_mirrored", muzzle, Mount.GameId );
		MountedEffects.Spawn( "jb_railgun_muzzleflash_glow2_straight", muzzle, Mount.GameId );

		var impact = new Transform( end, direction );
		MountedEffects.Spawn( "jb_railgun_end_impact", impact, Mount.GameId );
		MountedEffects.Spawn( "jb_railgun_end_impact_glow", impact, Mount.GameId );
		MountedEffects.Spawn( "jb_railgun_end_impact_glow_core", impact, Mount.GameId );
		MountedEffects.Spawn( "jb_railgun_end_impact_warp", impact, Mount.GameId );
		Tracer.Create( "effects/jb/railgun/railgun_tracer", start, travel.Normal, travel.Length, 320, 8, 10000,
			Mount.GameId, SpiralTint, growTime: 0.1f );

		var go = new GameObject( false, "Jabroni Railgun beam" ) { NetworkMode = NetworkMode.Never };
		var beam = go.AddComponent<RailgunEffect>();
		beam._start = start;
		beam._end = end;
		beam._direction = direction;
		beam._length = travel.Length;
		beam._core = MountedEffects.AddBeam( go, BeamMaterial, Mount.GameId );
		beam._spiral = MountedEffects.AddBeam( go, BeamMaterial, Mount.GameId );
		if ( !beam._core.IsValid() || !beam._spiral.IsValid() )
		{
			go.Destroy();
			return;
		}
		beam._core.Enabled = beam._spiral.Enabled = false;
		go.Enabled = true;
	}

	protected override void OnStart() => _age = 0;

	protected override void OnUpdate()
	{
		var age = (float)_age;
		if ( age >= MathF.Max( CoreDelay + CoreLife, _length / SpiralSpeed + SpiralLife ) )
		{
			GameObject.Destroy();
			return;
		}

		var coreTime = Math.Clamp( (age - CoreDelay) / CoreLife, 0, 1 );
		var brightness = coreTime <= 0 ? 0 : MathF.Min( coreTime * 10, 1 - coreTime );
		MountedEffects.SetBeam( _core, _start, _end, 36 * (1 - coreTime), 255 * brightness, CoreTint );

		var leading = MathF.Min( _length, age * SpiralSpeed );
		var trailing = MathF.Max( 0, (age - SpiralLife) * SpiralSpeed );
		_spiral.Enabled = leading > trailing;
		if ( !_spiral.Enabled ) return;

		// The PCF emits a rotating rope along the flight of its control-point particle.
		var points = _spiral.VectorPoints;
		points.Clear();
		var count = Math.Clamp( (int)MathF.Ceiling( (leading - trailing) / SpiralStep ), 1, 256 );
		for ( var i = 0; i <= count; i++ )
		{
			var distance = float.Lerp( trailing, leading, i / (float)count );
			var phase = (distance / 160 + age * 2) * MathF.Tau;
			var offset = (_direction.Right * MathF.Cos( phase ) + _direction.Up * MathF.Sin( phase )) * 4;
			points.Add( _start + _direction.Forward * distance + offset );
		}
		_spiral.Width = 6;
		_spiral.Color = SpiralTint;
	}
}
