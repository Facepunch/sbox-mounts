namespace CreationEngine;

/// <summary>
/// A swing of a weapon or a limb. Times are in seconds from where its animation starts, as it was animated.
/// </summary>
public sealed class MeleeAttack
{
	/// <summary>The animation's name.</summary>
	public string Clip { get; set; }

	/// <summary>How much of the animation is left out before it starts.</summary>
	public float Start { get; set; }

	/// <summary>How long it takes.</summary>
	public float Duration { get; set; }

	/// <summary>When another one can follow it.</summary>
	public float Recovery { get; set; }

	/// <summary>When it can be heard.</summary>
	public List<float> Swings { get; set; } = [];

	/// <summary>When it hits.</summary>
	public List<float> Hits { get; set; } = [];

	/// <summary>How much more it hurts than others.</summary>
	public float Strength { get; set; } = 1;
}

/// <summary>
/// The animations of an actor.
/// </summary>
public sealed class CreationMoves
{
	public string Idle { get; set; }
	public string Walk { get; set; }
	public string Run { get; set; }
	public string TurnLeft { get; set; }
	public string TurnRight { get; set; }

	/// <summary>How many degrees a second it turns by as it was animated.</summary>
	public float TurnLeftSpeed { get; set; }
	public float TurnRightSpeed { get; set; }

	public List<MeleeAttack> Attacks { get; set; } = [];
}
