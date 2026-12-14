namespace GoldSrc.Maps;

[Hide]
public sealed class DelayedUse : MapEntity
{
	[Property] public GameObject Activator { get; set; }
	[Property] public float Value { get; set; }
	[Property] public float FireAt { get; set; }

	private bool _fired;

	internal static DelayedUse Schedule( MapState map, string target, UseType use, string killTarget,
		float delay, GameObject activator, float value )
	{
		var go = new GameObject( true, "DelayedUse" ) { Parent = map.GameObject };
		var pending = go.AddComponent<DelayedUse>();
		pending.Map = map;
		pending.Target = target;
		pending.OutputUse = use;
		pending.OutputKillTarget = killTarget;
		pending.FireAt = Time.Now + delay;
		pending.Activator = activator;
		pending.Value = value;
		map.Entities.Add( pending );
		return pending;
	}

	internal sealed record Saved( string Target, UseType Use, string KillTarget, float Remaining, float Value,
		int ActivatorIndex, bool Player, bool Self, Vector3 Position );

	internal Saved Capture() => _fired ? null : new( Target, OutputUse, OutputKillTarget, FireAt - Time.Now, Value,
		Activator.IsValid() ? Activator.GetComponentInParent<MapEntity>()?.EntityIndex ?? -1 : -1,
		Activator.IsValid() && Activator.GetComponentInParent<PlayerController>().IsValid(), Activator == GameObject, WorldPosition );

	internal static void Restore( MapState map, Saved saved, PlayerController player )
	{
		var activator = saved.Player ? player?.GameObject : saved.ActivatorIndex < 0 ? null
			: map.Entities.FirstOrDefault( e => e.IsValid() && e.EntityIndex == saved.ActivatorIndex )?.GameObject;
		var pending = Schedule( map, saved.Target, saved.Use, saved.KillTarget, saved.Remaining, activator, saved.Value );
		pending.WorldPosition = saved.Position;
		if ( saved.Self ) pending.Activator = pending.GameObject;
	}

	protected override void OnFixedUpdate()
	{
		if ( !CanTrigger || Time.Now < FireAt ) return;
		if ( !_fired )
		{
			_fired = true;
			OnTrigger = Map.BuildOutput( Target, OutputUse, killName: OutputKillTarget );
			Fire( OnTrigger, Activator.IsValid() ? Activator : null, Value );
		}
		if ( OnTrigger is null || !IsRunningDoo( OnTrigger ) ) Kill();
	}

	protected override void OnDestroy()
	{
		if ( Map.IsValid() ) Map.Entities.Remove( this );
		base.OnDestroy();
	}
}
