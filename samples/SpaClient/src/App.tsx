import { useEffect, useState, type MouseEvent } from "react";

const API = import.meta.env.VITE_API ?? "";

interface UserWithPosts {
  id: number;
  name: string;
  posts: string[];
}

interface User {
  id: number;
  name: string;
}

// Two pages and pushState are enough to show a SPA's navigations; a real app would use a router.
export function App() {
  const [path, setPath] = useState(location.pathname);
  useEffect(() => {
    const back = () => setPath(location.pathname);
    addEventListener("popstate", back);
    return () => removeEventListener("popstate", back);
  }, []);
  const go = (event: MouseEvent<HTMLAnchorElement>) => {
    event.preventDefault();
    history.pushState(null, "", event.currentTarget.pathname);
    setPath(event.currentTarget.pathname);
  };

  const person = /^\/people\/(\d+)$/.exec(path)?.[1];
  return (
    <main>
      <nav>
        <a href="/" onClick={go}>Users and posts</a> · <a href="/people/1" onClick={go}>Person 1</a> ·{" "}
        <a href="/people/2" onClick={go}>Person 2</a>
      </nav>
      {person ? <Person id={person} /> : <UsersAndPosts />}
    </main>
  );
}

function UsersAndPosts() {
  const [loaded, setLoaded] = useState<string[]>([]);
  useEffect(() => {
    let current = true;
    const load = async (path: string) => {
      const users = (await (await fetch(API + path)).json()) as UserWithPosts[];
      if (current) setLoaded((done) => [...done, `${path}: ${users.length} users`]);
    };
    void Promise.all([load("/lab/nplus1"), load("/lab/fixed")]);
    return () => {
      current = false;
    };
  }, []);
  return (
    <>
      <h1>Users and posts</h1>
      <ul>{loaded.map((line) => <li key={line}>{line}</li>)}</ul>
    </>
  );
}

function Person({ id }: { id: string }) {
  const [user, setUser] = useState<User>();
  useEffect(() => {
    void fetch(`${API}/users/${id}`).then(async (response) => setUser((await response.json()) as User));
  }, [id]);
  return <h1>{user ? user.name : "Loading…"}</h1>;
}
