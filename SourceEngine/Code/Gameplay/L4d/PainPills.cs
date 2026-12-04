namespace Source1.L4d;

public sealed class PainPills : SurvivorConsumable
{
	protected override float UseDuration => 0.5f;
	protected override float TemporaryHealthPoints => 50;
	protected override void PlayUseSound() => Sounds.PlayWeaponSound( this, "single_shot" );
}
