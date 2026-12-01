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
/// How a weapon is made ready and then let go. Times are in seconds from where each animation starts, as it was animated.
/// </summary>
public sealed class RangedAttack
{
	// The animations' names.
	public string DrawClip { get; set; }
	public string HoldClip { get; set; }
	public string ReleaseClip { get; set; }

	/// <summary>How long it takes to be ready.</summary>
	public float DrawTime { get; set; }

	/// <summary>How much of that is just as fast with any weapon. It can't be let go before then.</summary>
	public float NockTime { get; set; }

	/// <summary>When what's shot is seen while it's made ready.</summary>
	public float AttachTime { get; set; }

	/// <summary>When it's let go.</summary>
	public float ReleaseTime { get; set; }

	/// <summary>How long letting it go takes.</summary>
	public float ReleaseDuration { get; set; }

	/// <summary>When it can be made ready again.</summary>
	public float Recovery { get; set; }

	/// <summary>When the next one is put in as it's let go, or zero if it isn't until it's made ready.</summary>
	public float ReattachTime { get; set; }

	/// <summary>When that one has been put in. It's in a hand until then.</summary>
	public float LoadTime { get; set; }

	/// <summary>How long it takes to be ready, at some speed.</summary>
	public float DrawTimeAt( float speed ) => NockTime + (DrawTime - NockTime) / speed;
}

/// <summary>
/// Something that's heard some time into an animation.
/// </summary>
public sealed class TimedSound
{
	public float Time { get; set; }
	public SoundEvent Sound { get; set; }

	/// <summary>Whether it stops along with the animation.</summary>
	public bool IsCut { get; set; }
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

	/// <summary>How it shoots, or null if it doesn't.</summary>
	public RangedAttack Ranged { get; set; }
}
