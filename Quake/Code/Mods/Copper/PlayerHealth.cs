namespace Quake.Mods.Copper;

[Hide]
public sealed partial class PlayerHealth : Component
{
	internal CampaignDifficulty Difficulty { get; set; }
	private TimeUntil nextTick, nextWaterCheck;
	private PlayerController player;
	private IDamageable health;
	private int drowning;
	private bool submerged, suppliedAir;

	internal void Healed( bool overheal ) => nextTick = overheal ? 5 : 1;

	protected override void OnStart()
	{
		player = GetComponent<PlayerController>();
		health = CampaignLoadout.Vitals( player );
		airUntil = Time.Now + 12;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || health is null || health.Health <= 0 ) return;
		if ( Difficulty.IsValid() && Difficulty.Liquids.IsValid() && nextWaterCheck <= 0 )
		{
			nextWaterCheck = 0.1f;
			UpdateWater( Difficulty.Liquids );
		}

		if ( !IsValid || health.Health <= 0 || nextTick > 0 ) return;
		if ( health.Health > health.MaxHealth )
		{
			if ( !submerged ) drowning = 0;
			health.Health -= 1;
			nextTick = 1;
		}
		else if ( drowning > 0 && (!submerged || suppliedAir) )
		{
			int divisor = Difficulty.Current == Skill.Nightmare ? 4 : 2;
			health.Health = System.MathF.Min( health.MaxHealth, health.Health + (drowning + divisor - 1) / divisor );
			drowning--;
			nextTick = 0.5f;
		}
	}
}
