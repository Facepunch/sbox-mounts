namespace Quake.Mods.Copper;

[Hide]
public sealed class TriggerRelay : Component
{
	public readonly record struct Choice( GameObject Target, Doo Output );
	[Property] public Component Map { get; set; }
	[Property] public int Count { get; set; }
	[Property] public bool Cooperative { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public bool MessageOnce { get; set; }
	[Property] public bool RandomTarget { get; set; }
	[Property] public string Message { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public string MessageSound { get; set; }
	[Property] public Doo Output { get; set; }
	[Property] public Choice[] Choices { get; set; }
	[Property] public GameObject[] Victims { get; set; }
	internal bool Locked { get; set; }
	private bool spent, firing;

	public void Activate( GameObject user )
	{
		if ( !Networking.IsHost || Locked || spent || firing || !Map.IsValid() ) return;
		if ( Count == -4 ) Count = PlayerCount.ForMode( Cooperative );
		spent = Count > 0 && --Count == 0;
		string message = RandomTarget ? null : Message;
		if ( MessageOnce ) Message = null;
		firing = true;
		_ = Fire( Map, user, WorldPosition, Delay, message, MessageSound, Sound, Output, Choices, Victims );
		firing = false;
		if ( spent && this.IsValid() ) GameObject.Destroy();
	}

	private static async Task Fire( Component map, GameObject user, Vector3 origin, float delay, string message,
		string messageSound, string sound, Doo output, Choice[] choices, GameObject[] victims )
	{
		if ( delay > 0 ) await GameTask.DelaySeconds( delay );
		if ( !map.IsValid() ) return;
		if ( !user.IsValid() ) user = null;
		TriggerMessage.Show( map, user, message, messageSound );
		if ( choices is not null )
		{
			int seen = 0;
			foreach ( var choice in choices )
			{
				if ( !choice.Target.IsValid() ) continue;
				seen++;
				if ( Game.Random.Int( 1, seen ) == 1 ) output = choice.Output;
			}
		}
		if ( output is not null ) map.RunDoo( output, c => c.SetArgument( "user", user ) );
		if ( victims is not null )
		{
			GameObject selected = null;
			int seen = 0;
			foreach ( var victim in victims )
			{
				if ( !victim.IsValid() ) continue;
				seen++;
				if ( Game.Random.Int( 1, seen ) == 1 ) selected = victim;
			}
			selected?.Destroy();
		}
		if ( sound is not null ) MapAudio.Play( sound, origin );
	}
}
