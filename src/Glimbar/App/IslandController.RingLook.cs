using Glimbar.Core.Security;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	public sealed record RingLook
	{
		public IslandWindow[] Hosts { get; set; }
		public ProcessRuleSet Rules { get; set; }
		public bool Game { get; set; }
		public nint Front { get; set; }

		public RingLook(IslandWindow[] hosts, ProcessRuleSet rules, bool game, nint front)
		{
			Hosts = hosts;
			Rules = rules;
			Game = game;
			Front = front;
		}

		public void Deconstruct(out IslandWindow[] hosts, out ProcessRuleSet rules, out bool game, out nint front)
		{
			hosts = Hosts;
			rules = Rules;
			game = Game;
			front = Front;
		}
	}
}
