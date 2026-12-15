using Glimbar.Core.Clipboard;

namespace Glimbar.Services.Integrations;

internal record struct ChatView(ChatLog Log, ChatSource Twitch, ChatSource YouTube);
