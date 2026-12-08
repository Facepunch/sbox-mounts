using Sandbox;
using System;

namespace UnrealEngine2.Postal2.Weapons;

public sealed partial class FuelTrail
{
	[Property] public GameObject FirePrefab { get; set; }
	[Property] public GameObject SmokePrefab { get; set; }
	[Property] public float FireSpacing { get; set; }
	[Property] public float FadeTime { get; set; }
	[Property] public float WaitAfterFade { get; set; }
	ParticleEffect fire, smoke;
	float fireCarry, smokeCarry;
	Vector3 velocityMin, velocityMax, smokeOffset;

	void UpdateStreak( float travelled, float elapsed )
	{
		if ( elapsed >= BurnLifetime + FadeTime ) return;
		float length = extent.Length;
		var start = fromEnd ? WorldPosition + extent : WorldPosition;
		var line = (fromEnd ? -extent.Normal : extent.Normal) * MathF.Min( length, travelled );
		if ( !fire.IsValid() )
		{
			fire = CreateStreak( FirePrefab, Math.Max( 10, (int)(length / FireSpacing) ) );
			var v = fire.InitialVelocity;
			var normal = WorldRotation.Up;
			velocityMin = new( v.X.Constants.x, v.Y.Constants.x, v.Z.Constants.x );
			velocityMax = new( v.X.Constants.y, v.Y.Constants.y, v.Z.Constants.y );
			float halfSpeed = velocityMax.z * 0.5f;
			if ( normal.z < -0.1f )
			{
				var spread = new Vector3( 1, 1, 0 ) * (normal.z * halfSpeed);
				velocityMin += spread;
				velocityMax -= spread;
			}
			else if ( normal.z < 0.1f )
			{
				velocityMin = new( (normal.x - 1) * halfSpeed, (normal.y - 1) * halfSpeed, velocityMin.z + halfSpeed );
				velocityMax = new( (normal.x + 1) * halfSpeed, (normal.y + 1) * halfSpeed, velocityMax.z + halfSpeed );
			}
			velocityMin.z *= 1 + normal.z;
			velocityMax.z *= 1 + normal.z;
			smokeOffset = (velocityMin + velocityMax) * (0.65f / 6);
			smokeOffset += normal * smokeOffset.Length;
		}
		float fade = elapsed > BurnLifetime ? (elapsed - BurnLifetime) / FadeTime : 0;
		var drop = Vector3.Up * (velocityMin.z * fade);
		SetVelocity( fire, velocityMin - drop, velocityMax - drop );
		EmitLine( fire, start, line, 1.4f * (1 - 0.5f * fade), ref fireCarry );
		if ( travelled < length ) return;
		if ( !smoke.IsValid() )
		{
			smoke = CreateStreak( SmokePrefab, Math.Max( 12, (int)(length / (4 * Units.InchesPerUnit)) ) );
			SetVelocity( smoke, velocityMin * 0.35f, velocityMax * 0.35f );
		}
		EmitLine( smoke, start + smokeOffset, line, 0.025f * (1 - 0.5f * fade), ref smokeCarry );
	}

	ParticleEffect CreateStreak( GameObject prefab, int count )
	{
		var visual = prefab.Clone( new Transform( WorldPosition, Rotation.Identity ), GameObject );
		visual.GetComponentInChildren<ParticleEmitter>().Enabled = false;
		var effect = visual.GetComponentInChildren<ParticleEffect>();
		effect.MaxParticles = count;
		return effect;
	}

	static void SetVelocity( ParticleEffect effect, Vector3 min, Vector3 max )
	{
		effect.InitialVelocity = new() { X = new( min.x, max.x ), Y = new( min.y, max.y ), Z = new( min.z, max.z ) };
	}

	static void EmitLine( ParticleEffect effect, Vector3 start, Vector3 line, float rate, ref float carry )
	{
		carry += effect.MaxParticles * rate * Time.Delta;
		int count = (int)carry;
		carry -= count;
		for ( int i = 0; i < Math.Min( count, effect.MaxParticles ); i++ )
			effect.Emit( start + line * Game.Random.Float( 0, 1 ) );
	}
}
