using Quake.Mods.Copper;

namespace Quake;

partial class MapBuilder
{
	private void AddCopperRelay( GameObject world, BSP.Entity entity )
	{
		if ( string.IsNullOrEmpty( entity.TargetName ) ) return;
		var go = new GameObject( world, true, entity.TargetName ) { WorldPosition = entity.Position };
		var relay = go.AddComponent<TriggerRelay>();
		relay.Map = runes;
		relay.Count = entity.GetInt( "count" );
		if ( relay.Count > 0 || relay.Count == -4 ) go.NetworkMode = NetworkMode.Object;
		relay.Cooperative = mode == MatchMode.Cooperative;
		relay.Delay = entity.GetFloat( "delay" );
		relay.Message = entity.GetString( "message" );
		int flags = entity.SpawnFlags;
		relay.MessageOnce = (flags & 1) != 0;
		relay.RandomTarget = (flags & 2) != 0;
		string sound = entity.GetString( "noise" );
		if ( string.IsNullOrEmpty( sound ) )
			sound = entity.GetInt( "sounds" ) switch { 1 => "misc/secret.wav", 2 => "misc/talk.wav", 3 => "misc/trigger1.wav", _ => null };
		if ( sound is not null ) relay.Sound = Host.AssetPath( PakDir, $"sound/{sound}", "vsnd" );
		else if ( !string.IsNullOrEmpty( relay.Message ) ) relay.MessageSound = Host.AssetPath( PakDir, "sound/misc/talk.wav", "vsnd" );
		if ( relay.RandomTarget ) wiring.Add( () => WireRandomRelay( relay, entity ) );
		else Wire( entity, output => relay.Output = output, includeDelay: false );
		RegisterInput( entity.TargetName, relay, nameof( relay.Activate ), true );
		RegisterRemoval( entity.TargetName, relay );
	}

	private void WireRandomRelay( TriggerRelay relay, BSP.Entity entity )
	{
		var choices = new List<TriggerRelay.Choice>();
		foreach ( var key in CopperTargetKeys )
		{
			if ( entity.GetString( key ) is not { Length: > 0 } name ) continue;
			if ( inputs.TryGetValue( name, out var targets ) )
				foreach ( var group in targets.GroupBy( t => t.Target.GameObject ) )
				{
					var action = new Doo();
					foreach ( var input in group ) action.Body.Add( Invoke( input.Target, input.Method, input.PassUser ) );
					choices.Add( new( group.Key, action ) );
				}
			if ( removals.TryGetValue( name, out var named ) )
				foreach ( var target in named.Select( t => t.GameObject ).Distinct() )
				{
					if ( targets?.Any( t => t.Target.GameObject == target || target.IsDescendant( t.Target.GameObject ) ) == true ) continue;
					choices.Add( new( target, null ) );
				}
		}
		relay.Choices = choices.ToArray();
		if ( entity.GetString( "killtarget" ) is not { Length: > 0 } kill || !removals.TryGetValue( kill, out var victims ) ) return;
		relay.Victims = victims.Select( t => t.GameObject ).Distinct().ToArray();
		foreach ( var victim in relay.Victims ) victim.NetworkMode = NetworkMode.Object;
	}
}
