namespace EvolutionEngine;

/// <summary>Gives a projectile of the Sandbox game the smoke and light that it has in the game, for as long as it flies.</summary>
public sealed class ProjectileTrail : Component
{
	/// <summary>The weapon's entry in Packages.bin, which names its projectile.</summary>
	[Property] public string GamePath { get; set; }

	readonly List<FxPlayer> _players = [];

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer || WeaponEffects.Find( GamePath )?.Projectile is not { } projectile ) return;
		var anchor = new FxAnchor( GameObject );
		foreach ( var part in projectile.Trail )
			if ( FxPlayer.Attach( anchor, part.Path, null, part.Place, null, part.Scale ) is { } player ) _players.Add( player );
	}

	protected override void OnDestroy()
	{
		foreach ( var player in _players )
			if ( player.IsValid() ) player.Finish();
	}
}
