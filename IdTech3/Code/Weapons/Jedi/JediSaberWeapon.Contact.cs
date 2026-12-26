namespace IdTech3.jedi;

public sealed partial class JediSaberWeapon
{
	[Sync( SyncFlags.FromHost )] private string ContactSequence { get; set; }
	[Sync( SyncFlags.FromHost )] private float ContactDuration { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeUntil ContactTime { get; set; }
	private bool RecoveringFromContact => ContactTime > 0;
	internal bool IsRecovering => RecoveringFromContact;
	private bool HasContactBlade => IsHeld && IsActive && Ignited && !SaberInFlight &&
		Holder is not JediNpc { IsKnockedDown: true };

	private readonly record struct ContactBlade( JediSaberWeapon Weapon, Vector3 Start, Vector3 End );

	private ContactBlade[] CollectContactBlades( Vector3 start, Vector3 end )
	{
		float reach = start.Distance( end ) + 64;
		var blades = new List<ContactBlade>();
		foreach ( var other in Scene.GetAllComponents<JediSaberWeapon>() )
		{
			if ( other == this || !other.HasContactBlade || other.Attacker == Attacker ||
				!other.Attacker.IsValid() || other.Attacker.WorldPosition.Distance( start ) > reach + 96 )
				continue;

			if ( other.GetBlade( out var a, out var b ) )
				blades.Add( new( other, a, b ) );
		}
		return blades.ToArray();
	}

	private bool TryBladeContact( Vector3 start, Vector3 end, ContactBlade[] blades )
	{
		if ( blades == null || start.Distance( end ) < .001f )
			return false;

		JediSaberWeapon defender = null;
		Vector3 contact = default, normal = default;
		float closest = float.PositiveInfinity;
		foreach ( var blade in blades )
		{
			var (onAttack, onDefense) = ClosestBladePoints( start, end, blade.Start, blade.End );
			float distance = onAttack.Distance( start );
			float tolerance = Math.Clamp( (SaberData?.Radius ?? 1) + (blade.Weapon.SaberData?.Radius ?? 1), 2, 6 );
			if ( distance >= closest || onAttack.Distance( onDefense ) > tolerance )
				continue;
			defender = blade.Weapon;
			closest = distance;
			contact = (onAttack + onDefense) * .5f;
			normal = (onAttack - onDefense).Normal;
		}

		if ( defender == null )
			return false;
		ResolveBladeContact( defender, contact, normal.IsNearlyZero() ? Vector3.Up : normal );
		return true;
	}

	private static (Vector3 Attack, Vector3 Defense) ClosestBladePoints( Vector3 a, Vector3 b, Vector3 c, Vector3 d )
	{
		var u = b - a;
		var v = d - c;
		var w = a - c;
		float uu = u.Dot( u ), uv = u.Dot( v ), vv = v.Dot( v );
		float uw = u.Dot( w ), vw = v.Dot( w );
		float denominator = uu * vv - uv * uv;
		float s = denominator > .0001f ? Math.Clamp( (uv * vw - vv * uw) / denominator, 0, 1 ) : 0;
		float t = Math.Clamp( (uv * s + vw) / Math.Max( vv, .0001f ), 0, 1 );
		s = Math.Clamp( (uv * t - uw) / Math.Max( uu, .0001f ), 0, 1 );
		return (a + u * s, c + v * t);
	}

	private void ResolveBladeContact( JediSaberWeapon defender, Vector3 position, Vector3 normal )
	{
		if ( defender.Attacking )
		{
			// MP clashes can bounce both attacks. Offense/defense power and angle tuning follow separately.
			defender.RecoverFromBladeContact( defender.BounceSequence() );
		}
		else if ( defender.CanGuard( GuardRay.Position ) )
		{
			bool breakParry = defender.ShowingGuard && SwingStyle == JediSaberStyle.Strong;
			defender.PresentGuard( position );
			if ( breakParry )
				defender.RecoverFromBladeContact( defender.BrokenParrySequence() );
		}

		RecoverFromBladeContact( BounceSequence() );
		SaberImpact( position, normal, false, true );
	}

	private string BounceSequence() => $"both_b1_{JediSaberRules.StartQuadrant( Cut )}___";

	private string BrokenParrySequence() => GuardDirection switch
	{
		1 => "both_h1_s1_bl",
		2 => "both_h1_s1_br",
		3 => "both_h1_s1_tl",
		4 => "both_h1_s1_tr",
		_ => "both_h1_s1_t_"
	};

	private void RecoverFromBladeContact( string sequence )
	{
		EnsureSampling();
		if ( sampler == null || !sampler.CurrentSequence.SequenceNames.Contains( sequence ) )
			sequence = JediSaberRules.ReturnSequence( SwingStyle, Cut );

		float duration = .25f;
		if ( sampler != null && sampler.CurrentSequence.SequenceNames.Contains( sequence ) )
		{
			sampler.CurrentSequence.Name = sequence;
			var clipDuration = sampler.CurrentSequence.Duration;
			if ( float.IsFinite( clipDuration ) )
				duration = Math.Clamp( clipDuration, .05f, 3 );
		}

		SwingAge = SwingDuration + ReturnDuration;
		queuedSwing = null;
		hadBlade = false;
		GuardTime = 0;
		ContactSequence = sequence;
		ContactDuration = duration;
		ContactTime = duration;
		SetNextFire( duration );
	}
}
