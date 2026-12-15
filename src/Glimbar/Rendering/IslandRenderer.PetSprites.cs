namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	public sealed record PetSprites
	{
		public string[] StepA { get; set; }

		public string[] StepB { get; set; }

		public string[] Sit { get; set; }

		public string[] Blink { get; set; }

		public string[] Sleep { get; set; }

		public PetSprites(string[] stepA, string[] stepB, string[] sit, string[] blink, string[] sleep)
		{
			this.StepA = stepA;
			this.StepB = stepB;
			this.Sit = sit;
			this.Blink = blink;
			this.Sleep = sleep;
		}

		public void Deconstruct(
			out string[] stepA,
			out string[] stepB,
			out string[] sit,
			out string[] blink,
			out string[] sleep)
		{
			stepA = StepA;
			stepB = StepB;
			sit = Sit;
			blink = Blink;
			sleep = Sleep;
		}
	}
}
