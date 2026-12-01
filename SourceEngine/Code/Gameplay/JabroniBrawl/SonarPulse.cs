using System;
using Sandbox.Npcs;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class SonarPulse : Component
{
	const float MarkDuration = 4;
	const string SoundPrefix = "JB.Weapon.Sonar.";
	record struct Contact( GameObject Target, TimeUntil ReturnAt );

	GameObject _sender;
	Queue<Contact> _contacts;

	internal static void Send( GameObject sender, Vector3 origin, float radius, float height )
	{
		if ( !sender.IsValid() ) return;
		BroadcastPing( origin );
		using ( Rpc.FilterInclude( sender.Network.Owner ?? Connection.Local ) )
			PresentRing( origin, radius );

		var nearby = sender.Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject )
			.Concat( sender.Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ) )
			.Concat( sender.Scene.GetAllComponents<Projectile>()
				.Where( projectile => projectile is PlacedJammer or PlacedTripmine or SurfaceCharge or RadarSensor { Deployed: true } )
				.Select( projectile => projectile.GameObject ) )
			.Distinct();
		var contacts = new List<Contact>();
		foreach ( var target in nearby )
		{
			if ( target == sender || !IsLive( target ) || IsFriendly( sender, target ) ) continue;
			var point = Npcs.CapturePoint( target );
			var delta = point - origin;
			if ( MathF.Abs( delta.z ) > height || delta.LengthSquared > radius * radius ) continue;

			// A return takes up to one second and is scheduled from the initial position.
			contacts.Add( new Contact( target, delta.Length / radius ) );
		}
		if ( contacts.Count == 0 ) return;

		var go = new GameObject( sender.Scene, false, "Sonar pulse" ) { NetworkMode = NetworkMode.Never };
		var pulse = go.AddComponent<SonarPulse>();
		pulse._sender = sender;
		pulse._contacts = new( contacts.OrderBy( x => (float)x.ReturnAt ) );
		go.Enabled = true;
	}

	static bool IsLive( GameObject target ) => target.IsValid() && Npcs.HealthOf( target ) is not { Health: <= 0 };

	static bool IsFriendly( GameObject sender, GameObject target )
	{
		var owner = target.GetComponent<Projectile>()?.Attacker ?? target;
		if ( owner == sender ) return true;
		var npc = sender.GetComponent<BaseNpc>();
		return npc.IsValid() && npc.GetDisposition( owner ) == Disposition.Friendly;
	}

	protected override void OnFixedUpdate()
	{
		if ( !IsLive( _sender ) )
		{
			GameObject.Destroy();
			return;
		}

		while ( _contacts.TryPeek( out var contact ) && contact.ReturnAt <= 0 )
		{
			_contacts.Dequeue();
			if ( !IsLive( contact.Target ) || _sender.GetComponentInChildren<RadioJam>() is { Jammed: true } ) continue;
			using var recipient = Rpc.FilterInclude( _sender.Network.Owner ?? Connection.Local );
			PresentReturn( _sender, Npcs.CapturePoint( contact.Target ), Npcs.IsPlayer( contact.Target ) );
		}

		if ( _contacts.Count == 0 ) GameObject.Destroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PresentReturn( GameObject sender, Vector3 point, bool player )
	{
		if ( Application.IsDedicatedServer || sender?.GetComponent<PlayerController>() is not { IsProxy: false } ) return;
		PlaySound( point, "Pong" );
		SonarDisplay.Mark( sender, point, player, MarkDuration );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BroadcastPing( Vector3 origin ) => PlaySound( origin, "Ping" );

	static void PlaySound( Vector3 position, string role )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( SoundPrefix + role, Mount.GameId ) is { } sound )
			Sound.Play( sound, position );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PresentRing( Vector3 origin, float radius )
	{
		if ( !Application.IsDedicatedServer ) SonarRing.Draw( origin, radius );
	}
}
