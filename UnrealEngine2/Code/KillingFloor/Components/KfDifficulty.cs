using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// Killing Floor's difficulty (<c>killingfloor_difficulty</c>), as KF's <c>GameDifficulty</c>: 1 Beginner, 2 Normal,
/// 4 Hard, 5 Suicidal, 7 Hell on Earth. In-between values fall to the level below, as in KF. A Zed takes it when it
/// spawns (<see cref="KfZed"/>), following <c>KFMonster.PostBeginPlay</c>: its health, its attack damage and its speed
/// scale by the tables below. Zeds already alive keep the difficulty they spawned with.
/// </summary>
public static class KfDifficulty
{
	public const string Variable = "killingfloor_difficulty";

	[ConVar( Variable, ConVarFlags.Server | ConVarFlags.Replicated, Min = 1, Max = 7,
		Help = "Killing Floor difficulty for newly spawned Zeds: 1 Beginner, 2 Normal, 4 Hard, 5 Suicidal, 7 Hell on Earth." )]
	public static int Level { get; set; } = 2;

	/// <summary>Health multiplier (<c>KFMonster.DifficultyHealthModifer</c>).</summary>
	public static float Health => Level >= 7 ? 1.75f : Level >= 5 ? 1.55f : Level >= 4 ? 1.35f : Level >= 2 ? 1f : 0.5f;

	/// <summary>
	/// Attack damage multiplier (<c>KFMonster.DifficultyDamageModifer</c>). KF takes a quarter off when there is only one
	/// player.
	/// </summary>
	public static float Damage
	{
		get
		{
			float scale = Level >= 7 ? 1.75f : Level >= 5 ? 1.5f : Level >= 4 ? 1.25f : Level >= 2 ? 1f : 0.3f;
			int players = Networking.IsActive ? Connection.All.Count : 1;
			return players == 1 ? scale * 0.75f : scale;
		}
	}

	/// <summary>Movement speed multiplier (<c>MovementSpeedDifficultyScale</c> in <c>KFMonster.PostBeginPlay</c>).</summary>
	public static float Speed => Level < 2 ? 0.95f : Level < 4 ? 1f : Level < 5 ? 1.15f : Level < 7 ? 1.22f : 1.3f;
}
