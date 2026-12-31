import "@testing-library/jest-dom/vitest";
import { webcrypto } from "node:crypto";

// jsdom provides randomUUID but lacks the browser digest API.
if (!crypto.subtle) Object.defineProperty(crypto, "subtle", { value: webcrypto.subtle });
