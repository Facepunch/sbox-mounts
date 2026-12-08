using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class PlayerHurt : MapEntity
{
	[Property] public float Damage { get; set; }
	[Property] public bool FireOnce { get; set; }

	public override void Trigger( GameObject activator = null ) => Apply( activator, UseType.Toggle );
	public override void TurnOn( GameObject activator = null ) => Apply( activator, UseType.On );
	public override void TurnOff( GameObject activator = null ) => Apply( activator, UseType.Off );
	public override void SetValue( float value, GameObject activator = null ) => Apply( activator, UseType.Set, value );

	void Apply( GameObject activator, UseType use, float value = 0 )
	{
		if ( !Networking.IsHost || !CanTrigger || !IsMasterTriggered( activator ) ) return;
		if ( activator.IsValid() && activator.GetComponent<PlayerController>() is { } player &&
			MapState.PlayerVitals( player ) is { Health: > 0 } vitals )
		{
			if ( Damage < 0 ) vitals.Health = System.Math.Min( vitals.MaxHealth, vitals.Health - Damage );
			else vitals.OnDamage( new EntityDamage( Damage, 0, GameObject, player.WorldPosition ) );
		}
		if ( Map.IsValid() )
			Fire( Map.BuildOutput( Target, use, OutputDelay, OutputKillTarget ), activator, value, detached: FireOnce );
		if ( FireOnce ) Kill();
	}
}
