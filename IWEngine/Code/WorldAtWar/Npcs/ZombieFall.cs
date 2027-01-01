namespace IWEngine.WorldAtWar;

/// <summary>What happens to an enemy's body when it dies.</summary>
public enum ZombieFall
{
	/// <summary>It goes limp at once.</summary>
	Limp,
	/// <summary>It goes limp once its death animation says so.</summary>
	Animated,
	/// <summary>It's gone after its death animation.</summary>
	Vanish
}
