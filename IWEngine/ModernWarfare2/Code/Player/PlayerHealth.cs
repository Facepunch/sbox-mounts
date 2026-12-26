namespace ModernWarfareTwo;

/// <summary>
/// The health of a player. Players belong to the game that this is mounted in, so it's found by name. Only the host
/// can change it.
/// </summary>
readonly struct PlayerHealth
{
	readonly Component _player;
	readonly PropertyDescription _now, _most;

	PlayerHealth( Component player, PropertyDescription now, PropertyDescription most ) => (_player, _now, _most) = (player, now, most);

	/// <summary>Null in games whose players have no such thing.</summary>
	public static PlayerHealth? Of( PlayerController controller )
	{
		foreach ( var component in controller.GetComponents<Component.IDamageable>() )
		{
			if ( component is not Component player || Game.TypeLibrary.GetType( player.GetType() ) is not { } type ) continue;
			if ( type.GetProperty( "Health" ) is { CanWrite: true } now && type.GetProperty( "MaxHealth" ) is { CanWrite: true } most && now.PropertyType == typeof( float ) && most.PropertyType == typeof( float ) )
				return new( player, now, most );
		}
		return null;
	}

	public float Now => (float)_now.GetValue( _player );
	public float Most => (float)_most.GetValue( _player );

	public void Hurt( DamageInfo how ) => (_player as Component.IDamageable)?.OnDamage( how );

	public void SetNow( float health ) => _now.SetValue( _player, health );

	public void SetMost( float health )
	{
		_most.SetValue( _player, health );
		if ( Now > health ) SetNow( health );
	}
}
