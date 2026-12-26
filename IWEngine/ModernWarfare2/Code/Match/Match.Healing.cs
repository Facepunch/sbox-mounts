namespace ModernWarfareTwo;

// Nobody needs a medic here: wounds close by themselves after a while without new ones
public sealed partial class Match
{
	/// <summary>Seconds without a hit until someone gets better.</summary>
	const float RestTime = 5;
	/// <summary>Those who have less than this share of their health see and hear it. They only get this much back at a time.</summary>
	const float NearDeath = 0.35f, Reddens = 0.55f, HealStep = 0.1f, HealGap = 0.05f;
	const float BreathWait = 2, PulseTime = 0.87f;

	/// <summary>Let a player's wounds heal, on the host.</summary>
	void Heal( PlayerController player, Entry entry )
	{
		if ( !entry.NextHeal || PlayerHealth.Of( player ) is not { Now: > 0, Most: > 0 } health ) return;
		if ( Hardcore ) return;
		entry.NextHeal = HealGap;
		float share = health.Now / health.Most;
		if ( share >= 1 )
		{
			(entry.IsWeak, entry.LastHealth) = (false, health.Now);
			return;
		}
		if ( share <= NearDeath && !entry.IsWeak ) (entry.IsWeak, entry.SinceHurt) = (true, 0);
		if ( health.Now < entry.LastHealth ) entry.SinceHurt = 0;
		entry.LastHealth = health.Now;
		if ( entry.SinceHurt < RestTime ) return;
		health.SetNow( (entry.IsWeak ? MathF.Min( 1, share + HealStep ) : 1) * health.Most );
		entry.LastHealth = health.Now;
		if ( health.Now >= health.Most ) Recovered( IdOf( player ) );
	}

	bool _wasHurt;
	TimeUntil _nextBreath;

	/// <summary>Players hear themselves breathe when they are badly hurt, and a sigh once they are well.</summary>
	void Breathe()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || Phase != MatchPhase.Play || !ClassicRules || Mount?.Sounds is not { } sounds ) return;
		if ( Me is not { } me || PlayerHealth.Of( me ) is not { Now: > 0, Most: > 0 } health )
		{
			(_wasHurt, _nextBreath) = (false, BreathWait);
			return;
		}
		float share = health.Now / health.Most;
		if ( share < NearDeath )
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

	float _redness;

	/// <summary>The edges of the screen turn red and throb for those who are badly hurt.</summary>
	void DrawWounds( Painter hud, PlayerController me )
	{
		float share = PlayerHealth.Of( me ) is { Most: > 0 } health ? health.Now / health.Most : 1;
		_redness = share < Reddens ? 1 : MathF.Max( 0, _redness - Time.Delta );
		if ( _redness <= 0 ) return;
		float beat = RealTime.Now % PulseTime / PulseTime;
		float pulse = beat < 0.17f ? MathX.Lerp( 0.6f, 1, beat / 0.17f ) : MathX.Lerp( 1, 0.6f, (beat - 0.17f) / 0.83f );
		Picture( hud, "overlay_low_health", new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White.WithAlpha( _redness * pulse ) );
	}
}
