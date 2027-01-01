using Sandbox;

namespace SourceEngine2.Base;

// Keep the same phase for late joiners without networking each switch.
[Hide]
sealed class LightSequence : Component
{
	[Property] public Light[] Lights { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public float Delay { get; set; }

	int current;

	protected override void OnUpdate()
	{
		if ( Lights is not { Length: > 0 } || Interval <= 0 ) return;
		var next = Time.Now % Interval < Delay ? -1 : (int)(Time.Now / Interval) % Lights.Length;
		if ( next == current ) return;
		if ( current >= 0 && Lights[current].IsValid() ) Lights[current].Enabled = false;
		if ( next >= 0 && Lights[next].IsValid() ) Lights[next].Enabled = true;
		current = next;
	}
}
