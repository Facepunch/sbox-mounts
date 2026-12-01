namespace Source1.JabroniBrawl;

[Hide]
public sealed class DisplacerDestination : Component, IMapInput
{
	[Property, Sync( SyncFlags.FromHost )] public bool Disabled { get; set; }

	public void EnableTarget() => Disabled = false;
	public void DisableTarget() => Disabled = true;
	public void ToggleTarget() => Disabled = !Disabled;

	Doo.Block IMapInput.BuildInput( string input, string parameter, bool hasUser )
	{
		var method = input.ToLowerInvariant() switch
		{
			"enabledisplacertarget" or "enable" => nameof( EnableTarget ),
			"disabledisplacertarget" or "disable" => nameof( DisableTarget ),
			"toggledisplacertarget" or "toggle" => nameof( ToggleTarget ),
			_ => null
		};
		return method is null ? null : this.Call( method );
	}

	internal static bool TryTeleport( GameObject target )
	{
		if ( !Networking.IsHost || !target.IsValid() || Npcs.HealthOf( target ) is { Health: <= 0 } ) return false;
		if ( !Npcs.IsPlayer( target ) && !target.GetComponent<Sandbox.Npcs.BaseNpc>().IsValid()
			&& target.GetComponent<Rigidbody>() is not { MotionEnabled: true } ) return false;

		var destinations = target.Scene.GetAllComponents<DisplacerDestination>()
			.Where( marker => !marker.Disabled && HasClearance( target, marker.WorldPosition ) )
			.OrderBy( marker => marker.WorldPosition.DistanceSquared( target.WorldPosition ) ).ToArray();
		if ( destinations.Length == 0 ) return false;

		// When the map supplies several destinations, the original removes the nearest one.
		var selected = destinations[Game.Random.Int( destinations.Length > 1 ? 1 : 0, destinations.Length - 1 )];
		var position = selected.WorldPosition;
		TeleportTrigger.MoveActor( target, position, selected.WorldRotation, turn: true, stop: false );
		Teleported( position );
		return true;
	}

	static bool HasClearance( GameObject target, Vector3 destination )
	{
		var bounds = target.GetComponent<Rigidbody>() is { IsValid: true } body ? body.GetWorldBounds() : target.GetBounds();
		var inset = Vector3.One * 0.125f;
		var localOrigin = target.WorldPosition;
		var hull = new BBox( bounds.Mins - localOrigin + inset, bounds.Maxs - localOrigin - inset );
		var check = target.Scene.Trace.Ray( destination + Vector3.Up * 0.125f, destination + Vector3.Up * 0.25f )
			.Size( hull ).WithoutTags( "trigger", "projectile" ).IgnoreGameObjectHierarchy( target ).Run();
		return !check.Hit && !check.StartedSolid;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Teleported( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "JB.Projectile.Displacer.Teleported", Mount.GameId ) is { } sound )
			Sound.Play( sound, position );
	}
}
