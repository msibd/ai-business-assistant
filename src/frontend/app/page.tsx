"use client";

import { useEffect } from "react";
import { useRouter } from "next/navigation";
import { homePathFor, useAuth } from "@/lib/auth";
import { Loading } from "@/lib/guards";

/** Entry: signed-in users go to their clinic (or onboarding), everyone else to sign in. */
export default function Home() {
  const { me } = useAuth();
  const router = useRouter();

  useEffect(() => {
    if (me === null) router.replace("/login");
    else if (me) router.replace(homePathFor(me));
  }, [me, router]);

  return <Loading />;
}
