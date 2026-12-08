namespace GoldSrc.Maps;

[Hide]
public sealed class DelayedUse : MapEntity
{
	[Property] public GameObject Activator { get; set; }
	[Property] public float Value { get; set; }
	[Property] public float FireAt { get; set; }

	private bool _started;

	public void Begin( Doo output, GameObject activator, float value = 0f )
	{
		OnTrigger = output;
		Activator = activator;
		Value = value;
		RunOutput();
	}

	private void RunOutput()
	{
		_started = true;
		Fire( OnTrigger, Activator.IsValid() ? Activator : null, Value );
	}

	protected override void OnFixedUpdate()
	{
		if ( !CanTrigger || Time.Now < FireAt ) return;
		if ( !_started ) RunOutput();
		if ( !IsRunningDoo( OnTrigger ) ) Kill();
	}

	protected override void OnDestroy()
	{
		if ( Map.IsValid() ) Map.Entities.Remove( this );
		base.OnDestroy();
	}
}
