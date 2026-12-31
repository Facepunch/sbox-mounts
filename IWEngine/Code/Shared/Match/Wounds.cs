namespace IWEngine;

/// <summary>Nobody needs a medic: wounds close by themselves after a while without new ones. This is one player's, on the host.</summary>
sealed class Wounds
{
	/// <summary>Seconds without a hit until someone gets better.</summary>
	const float RestTime = 5;
	/// <summary>Those who have less than this share of their health see and hear it. They only get this much back at a time.</summary>
	internal const float NearDeath = 0.35f;
	const float HealStep = 0.1f, HealGap = 0.05f;

	TimeUntil _nextHeal;
	TimeSince _sinceHurt;
	float _last;
	bool _isWeak;

	/// <summary>Someone is new here, or back from the dead.</summary>
	public void Forget( float health ) => (_last, _isWeak) = (health, false);

	/// <summary>Let them heal, and tell whether they just did completely.</summary>
	public bool Heal( PlayerController player )
	{
		if ( !_nextHeal || PlayerHealth.Of( player ) is not { Now: > 0, Most: > 0 } health ) return false;
		_nextHeal = HealGap;
		float share = health.Now / health.Most;
		if ( share >= 1 )
		{
			(_isWeak, _last) = (false, health.Now);
			return false;
		}
		if ( share <= NearDeath && !_isWeak ) (_isWeak, _sinceHurt) = (true, 0);
		if ( health.Now < _last ) _sinceHurt = 0;
		_last = health.Now;
		if ( _sinceHurt < RestTime ) return false;
		health.SetNow( (_isWeak ? MathF.Min( 1, share + HealStep ) : 1) * health.Most );
		_last = health.Now;
		return health.Now >= health.Most;
	}
}

/// <summary>What the player at this computer sees and hears of their own wounds.</summary>
/// <param name="reddens">The share of health below which the screen turns red.</param>
sealed class Pain( float reddens )
{
	const float BreathWait = 2, PulseTime = 0.87f;

	bool _wasHurt;
	TimeUntil _nextBreath;
	float _redness;

	/// <summary>Players hear themselves breathe when they are badly hurt, and a sigh once they are well.</summary>
	public void Breathe( SoundPlayer sounds, PlayerController me )
	{
		if ( !me.IsValid() || PlayerHealth.Of( me ) is not { Now: > 0, Most: > 0 } health )
		{
			(_wasHurt, _nextBreath) = (false, BreathWait);
			return;
		}
		float share = health.Now / health.Most;
		if ( share < Wounds.NearDeath )
		{
			_wasHurt = true;
			if ( !_nextBreath ) return;
			sounds.PlayFlat( "breathing_hurt" );
			_nextBreath = 0.98f + Game.Random.Float( 0.8f );
		}
		else if ( share >= 1 && _wasHurt )
		{
			_wasHurt = false;
			sounds.PlayFlat( "breathing_better" );
		}
	}

	/// <summary>The edges of the screen turn red and throb for those who are badly hurt.</summary>
	public void Draw( Painter hud, IWMount game, PlayerController me )
	{
		float share = PlayerHealth.Of( me ) is { Most: > 0 } health ? health.Now / health.Most : 1;
		_redness = share < reddens ? 1 : MathF.Max( 0, _redness - Time.Delta );
		if ( _redness <= 0 ) return;
		float beat = RealTime.Now % PulseTime / PulseTime;
		float pulse = beat < 0.17f ? MathX.Lerp( 0.6f, 1, beat / 0.17f ) : MathX.Lerp( 1, 0.6f, (beat - 0.17f) / 0.83f );
		HudBrush.Picture( hud, game, "overlay_low_health", new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White.WithAlpha( _redness * pulse ) );
	}
}
