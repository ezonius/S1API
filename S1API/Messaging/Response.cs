#if (IL2CPPMELON)
using S1Messaging = Il2CppScheduleOne.Messaging;
#elif MONOMELON
using S1Messaging = ScheduleOne.Messaging;
#endif
using System;

namespace S1API.Messaging
{
    /// <summary>
    /// Represents a message response displayed for the player.
    /// </summary>
    public class Response
    {
        /// <summary>
        /// INTERNAL: The instance of the response in-game.
        /// </summary>
        internal readonly S1Messaging.Response S1Response;

        /// <summary>
        /// Creates a new response for displaying in-game.
        /// </summary>
        public Response() => S1Response = new S1Messaging.Response();

        /// <summary>
        /// INTERNAL: Creates a response from the in-game response instance.
        /// </summary>
        /// <param name="response"></param>
        internal Response(S1Messaging.Response response) => S1Response = response;

        /// <summary>
        /// A callback for when the response is triggered.
        /// </summary>
        public Action? OnTriggered
        {
            get => S1Response.OnResponseChosen == null ? null : new Action(() => S1Response.OnResponseChosen.Invoke());
            set => S1Response.OnResponseChosen = value;
        }

        /// <summary>
        /// The unique identifier for this response.
        /// </summary>
        public string Label
        {
            get => S1Response._label;
            set => S1Response._label = value;
        }

        /// <summary>
        /// The text displayed in-game for the player.
        /// </summary>
        public string Text
        {
            get => S1Response.GetText(new S1Messaging.ResolverContext());
            set => S1Response._text = new S1Messaging.ResolvableText(
                new S1Messaging.ResolvableArg(S1Messaging.EResolverType.Literal, value));
        }
    }
}
