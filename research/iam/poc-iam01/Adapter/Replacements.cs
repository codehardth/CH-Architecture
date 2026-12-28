using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.DependencyInjection;

namespace AuthenticationBoundary.AspNetCore;

// A policy and a JWT handler only describe protection while the framework services apply them.
// Any of these can let a caller through without a valid token.
internal static class Replacements
{
    public static string[] Find(IServiceProvider services)
    {
        try
        {
            bool Replaced<TService>(Type original) where TService : class =>
                services.GetServices<TService>().Any(s => s.GetType().Assembly != original.Assembly);
            var service = Replaced<IAuthenticationService>(typeof(AuthenticationService)) ||
                Replaced<IAuthenticationHandlerProvider>(typeof(AuthenticationHandlerProvider)) ||
                Replaced<IAuthenticationSchemeProvider>(typeof(AuthenticationSchemeProvider)) ||
                Replaced<IPolicyEvaluator>(typeof(PolicyEvaluator)) ||
                Replaced<IAuthorizationMiddlewareResultHandler>(typeof(AuthorizationMiddlewareResultHandler)) ||
                Replaced<IAuthorizationService>(typeof(DefaultAuthorizationService)) ||
                Replaced<IAuthorizationEvaluator>(typeof(DefaultAuthorizationEvaluator)) ||
                Replaced<IAuthorizationHandlerProvider>(typeof(DefaultAuthorizationHandlerProvider)) ||
                Replaced<IAuthorizationHandlerContextFactory>(typeof(DefaultAuthorizationHandlerContextFactory));
            var handler = services.GetServices<IAuthorizationHandler>().Any(h => CanAdmitAnonymous(h.GetType()));
            string?[] codes = [service ? "ReplacedSecurityService" : null, handler ? "BroadAuthorizationHandler" : null];
            return codes.OfType<string>().ToArray();
        }
        catch (Exception)
        {
            // A service that cannot be created outside a request leaves the question open.
            return ["UnresolvedSecurityService"];
        }
    }

    // A handler derived from AuthorizationHandler<T> only receives requirements of type T.
    // Other handlers see every requirement, including the one that rejects anonymous callers.
    private static bool CanAdmitAnonymous(Type type)
    {
        if (type.Assembly == typeof(PassThroughAuthorizationHandler).Assembly) return false;
        var entry = type.GetMethod(nameof(IAuthorizationHandler.HandleAsync), [typeof(AuthorizationHandlerContext)])?.DeclaringType;
        if (entry is not { IsGenericType: true } || entry.GetGenericTypeDefinition() is var definition &&
            definition != typeof(AuthorizationHandler<>) && definition != typeof(AuthorizationHandler<,>)) return true;
        return entry.GetGenericArguments()[0].IsAssignableFrom(typeof(DenyAnonymousAuthorizationRequirement));
    }
}
