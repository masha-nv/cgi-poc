import { useEffect, useState } from "react";
import "./App.css";

interface User {
  id: number;
  username: string;
  email: string;
}

interface CopyJobPayload {
  sourceEnvironment: string;
  targetEnvironment: string;
  sourceTable: string;
  targetTable: string;
}

function App() {
  const [sourceDb, setSourceDb] = useState<string>();
  const [targetDb, setTargetDb] = useState<string>();
  const [users, setUsers] = useState<User[]>();

  async function getUsers() {
    const response = await fetch("/api/users");

    if (!response.ok) {
      console.error("Failed to fetch users");
      return;
    }

    const data = await response.json();
    setUsers(data.dev);
  }

  useEffect(() => {
    getUsers();
  }, []);

  useEffect(() => {
    console.log(users);
  }, [users]);

  async function handleDataTransfer(): Promise<void> {
    const job: CopyJobPayload = {
      sourceEnvironment: sourceDb!,
      targetEnvironment: targetDb!,
      sourceTable: "users",
      targetTable: "users",
    };
    try {
      const response = await fetch("/api/copy", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(job),
      });

      if (!response.ok) {
        console.error("API error:", response.statusText);
        return;
      }

      console.log("Data transfer requested");
    } catch (error) {
      console.error("Network error:", error);
    }
  }

  return (
    <>
      <h1>Data Bridge POC</h1>
      <section>
        <h3>Move Data</h3>
        <input type='text' placeholder='table' />
        <div>
          Source:
          <label htmlFor='Dev-source'>Dev</label>
          <input
            onChange={() => setSourceDb("dev")}
            value={sourceDb}
            type='radio'
            name='env-source'
            id='Dev-source'
          />
          <label htmlFor='Dev-source'>Test</label>
          <input
            onChange={() => setSourceDb("test")}
            value={sourceDb}
            type='radio'
            name='env-source'
            id='Test-source'
          />
        </div>
        <div>
          Target:
          <label htmlFor='Dev-source'>Dev</label>
          <input
            onChange={() => setTargetDb("dev")}
            type='radio'
            value={targetDb}
            name='env-target'
            id='Dev-source'
          />
          <label htmlFor='Dev-source'>Test</label>
          <input
            onChange={() => setTargetDb("test")}
            type='radio'
            value={targetDb}
            name='env-target'
            id='Test-source'
          />
        </div>
        <div>
          <button onClick={() => handleDataTransfer()}>Submit</button>
        </div>
      </section>
    </>
  );
}

export default App;
