import { useNavigate } from '@tanstack/react-router';
import { useEffect, type ReactNode } from 'react';

import { useMe } from '../auth/useMe';

/**
 * Renders its children only for a signed-in caller, and sends everyone else to
 * /login.
 */
export default function RequireAuth({ children }: { children: ReactNode }) {
  const navigate = useNavigate();
  const { data: user, errorUpdateCount } = useMe();

  // Only the API's own 401. One that does not answer says nothing about the session,
  // which outlives a restart (042).
  const unauthenticated = user === null;

  useEffect(() => {
    if (unauthenticated) {
      void navigate({ to: '/login', replace: true });
    }
  }, [unauthenticated, navigate]);

  if (user) {
    return <>{children}</>;
  }

  // The count, not isError: each new attempt goes back to pending, and the message would blink.
  if (!unauthenticated && errorUpdateCount > 0) {
    return (
      <p role="status" className="text-muted-foreground px-4 py-20 text-center text-sm">
        Não foi possível falar com o servidor. Tentando de novo…
      </p>
    );
  }

  // Nothing while the answer is unknown. Flashing the login page at someone who turns
  // out to be signed in is worse than a blank frame for one request.
  return null;
}
