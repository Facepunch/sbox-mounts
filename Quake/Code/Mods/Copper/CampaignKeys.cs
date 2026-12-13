using System;

namespace Quake.Mods.Copper;

[Hide]
public sealed class CampaignKeys : Component, Component.INetworkListener
{
	public readonly record struct Counts( int Silver, int Gold );
	[Property] public bool Cooperative { get; set; }
	[Property] public bool Deathmatch { get; set; }
	[Property] public string Sound { get; set; }
	[Sync( SyncFlags.FromHost )] private NetDictionary<Guid, Counts> Held { get; set; } = new();

	private readonly HashSet<Guid> participants = [];

	private static Guid Owner( PlayerController player ) => (player.Network.Owner ?? Connection.Local).Id;

	internal Counts Balance( PlayerController player ) => Held.GetValueOrDefault( Owner( player ) );

	internal bool Give( PlayerController player, KeyRing.KeyColor color )
	{
		var old = Balance( player );
		var updated = color == KeyRing.KeyColor.Gold ? old with { Gold = Math.Min( 15, old.Gold + 1 ) }
			: old with { Silver = Math.Min( 15, old.Silver + 1 ) };
		if ( old == updated ) return false;
		Set( Owner( player ), updated, player );
		if ( Sound is not null ) MapAudio.Play( Sound, player.WorldPosition );
		return true;
	}

	internal bool Spend( PlayerController player, KeyRing.KeyColor required )
	{
		var keys = Balance( player );
		bool silver = required.HasFlag( KeyRing.KeyColor.Silver ), gold = required.HasFlag( KeyRing.KeyColor.Gold );
		if ( (silver && keys.Silver == 0) || (gold && keys.Gold == 0) ) return false;
		// A door requiring both checks both colors, then takes the silver key.
		Set( Owner( player ), silver ? keys with { Silver = keys.Silver - 1 } : keys with { Gold = keys.Gold - 1 }, player );
		return true;
	}

	internal void Restore( PlayerController player )
	{
		participants.Add( Owner( player ) );
		Show( player, Balance( player ) );
	}

	internal void OnPlayerDeath( PlayerController player )
	{
		var id = Owner( player );
		if ( !Held.ContainsKey( id ) ) return;
		if ( IsCooperative ) Transfer( id );
		else Held.Remove( id );
	}

	void Component.INetworkListener.OnDisconnected( Connection channel )
	{
		if ( !Networking.IsHost ) return;
		participants.Remove( channel.Id );
		if ( !Held.ContainsKey( channel.Id ) ) return;
		if ( IsCooperative ) Transfer( channel.Id );
		Held.Remove( channel.Id );
	}

	private bool IsCooperative => Cooperative || (!Deathmatch && CampaignLoadout.IsMultiplayer);

	private void Transfer( Guid owner )
	{
		var remaining = Held[owner];
		var clients = Connection.All.ToArray();
		int start = Array.FindIndex( clients, client => client.Id == owner );
		for ( int i = 1; i <= clients.Length && remaining != default; i++ )
		{
			var id = clients[(start + i) % clients.Length].Id;
			if ( id == owner ) continue;
			var recipient = Scene.GetAllComponents<PlayerController>().FirstOrDefault( player => Owner( player ) == id );
			if ( !recipient.IsValid() && !participants.Contains( id ) ) continue;
			var current = Held.GetValueOrDefault( id );
			int silver = Math.Min( 15 - current.Silver, remaining.Silver );
			int gold = Math.Min( 15 - current.Gold, remaining.Gold );
			if ( silver + gold == 0 ) continue;
			Set( id, new( current.Silver + silver, current.Gold + gold ), recipient );
			remaining = new( remaining.Silver - silver, remaining.Gold - gold );
			if ( recipient.IsValid() && Sound is not null ) MapAudio.Play( Sound, recipient.WorldPosition );
		}
		Set( owner, remaining, null );
	}

	private void Set( Guid id, Counts keys, PlayerController player )
	{
		if ( keys == default ) Held.Remove( id );
		else Held[id] = keys;
		if ( player.IsValid() ) Show( player, keys );
	}

	private static void Show( PlayerController player, Counts keys )
	{
		var ring = player.GetComponent<KeyRing>();
		if ( keys == default && !ring.IsValid() ) return;
		ring ??= player.GetOrAddComponent<KeyRing>();
		ring.Keys = (keys.Silver > 0 ? KeyRing.KeyColor.Silver : 0) | (keys.Gold > 0 ? KeyRing.KeyColor.Gold : 0);
	}
}
