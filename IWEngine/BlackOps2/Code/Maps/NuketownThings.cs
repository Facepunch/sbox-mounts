namespace BlackOps2;

/// <summary>A dummy in one of the gardens, and what is solid about it.</summary>
sealed record MannequinPlan( string Model, Transform At, Formats.ZoneBrush[] Blocks, Transform BlocksAt );

enum HandKind { Ones, Tens, Clock }

/// <summary>What the kills of everyone together do in Nuketown: the sign loses one for each, and the clock tower gets closer to midnight.</summary>
[Hide]
public sealed class KillHand : Component
{
	const float Turn = 36, TurnTime = 0.5f, ClockTime = 1;

	internal HandKind Kind { get; set; }
	internal Rotation Rest { get; set; }
	float _angle = float.NaN, _goal;

	static float GoalOf( HandKind kind, int kills ) => kind switch
	{
		HandKind.Ones => Turn * (1 - kills),
		HandKind.Tens => Turn * (1 - (kills + 9) / 10),
		// Three steps to midnight, and back again
		_ => (ZombiesMode.ClockMoves( kills ) % 4) switch { 1 => -90, 2 => -60, 3 => -30, _ => 0 }
	};

	protected override void OnUpdate()
	{
		if ( ZombiesMode.Current is not { } mode ) return;
		float goal = GoalOf( Kind, mode.KillsOfAll );
		if ( float.IsNaN( _angle ) ) _angle = _goal = goal;
		if ( goal != _goal )
		{
			_goal = goal;
			(Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayAt( Kind == HandKind.Clock ? "zmb_clock_hand" : "zmb_counter_flip", WorldPosition );
		}
		float speed = Kind == HandKind.Clock ? 90 / ClockTime : MathF.Max( Turn, MathF.Abs( _goal - _angle ) ) / TurnTime;
		_angle = MathX.Approach( _angle, _goal, speed * Time.Delta );
		WorldRotation = Rest * (Kind == HandKind.Clock ? Rotation.FromPitch( _angle ) : Rotation.FromRoll( _angle ));
	}
}

/// <summary>Loses its head when someone shoots it.</summary>
[Hide]
public sealed class Mannequin : Component
{
	internal int Index { get; set; }
	internal GameObject Head { get; set; }
	internal GameObject Rest { get; set; }
	bool _hasHead = true;

	protected override void OnUpdate()
	{
		if ( ZombiesMode.Current is not { } mode ) return;
		bool there = !mode.IsOpen( ZombiesMode.GoneName( Index ) ), head = there && !mode.IsOpen( ZombiesMode.HeadName( Index ) );
		if ( Rest.IsValid() && Rest.Enabled != there ) Rest.Enabled = there;
		if ( Head.IsValid() && Head.Enabled != head ) Head.Enabled = head;
		if ( _hasHead && !head && there ) (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayAt( "dst_generic_glass_small", WorldPosition + Vector3.Up * 60 );
		_hasHead = head;
	}
}

[Hide]
public sealed class MannequinHead : Component, Component.IDamageable
{
	internal int Index { get; set; }

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( damage.Attacker?.GetComponentInParent<PlayerController>() is { } player ) ZombiesMode.Behead( player, Index );
	}
}
