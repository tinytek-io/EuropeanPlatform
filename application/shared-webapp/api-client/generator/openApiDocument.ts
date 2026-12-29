// The parts of an OpenAPI 3.0 document the generator reads. Anything else in a document is either ignored on purpose
// or rejected with an error by the code that walks it.

export type Schema = {
  $ref?: string;
  additionalProperties?: boolean | Schema;
  allOf?: Schema[];
  anyOf?: Schema[];
  description?: string;
  enum?: unknown[];
  format?: string;
  items?: Schema;
  nullable?: boolean;
  oneOf?: Schema[];
  properties?: Record<string, Schema>;
  required?: string[];
  type?: string;
  "x-enumNames"?: string[];
};

export type Parameter = {
  $ref?: string;
  name: string;
  in: string;
  required?: boolean;
  schema?: Schema;
};

export type Content = Record<string, { schema?: Schema }>;

export type Operation = {
  operationId?: string;
  parameters?: Parameter[];
  requestBody?: { $ref?: string; required?: boolean; content: Content };
  responses?: Record<string, { $ref?: string; content?: Content }>;
};

export type NamedOperation = Operation & { operationId: string };

// A path item holds one operation per HTTP method, next to entries the generator does not support.
export type PathItem = Record<string, Operation | undefined>;

export type OpenApiDocument = {
  openapi?: unknown;
  paths?: Record<string, PathItem>;
  components?: { schemas?: Record<string, Schema> };
};

export type EnumMember = { name: string; value: string };

// What is collected while the types are written: the named enums, and the operations the paths point to.
export type GenerationContext = {
  enums: Map<string, EnumMember[]>;
  operations: NamedOperation[];
};
