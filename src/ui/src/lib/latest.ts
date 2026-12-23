/** Só vale a resposta do pedido que ainda corresponde à tela: a velha é ignorada, com ou sem falha. */
export function latestOnly() {
  let revision = 0;
  return {
    invalidate() {
      revision++;
    },
    /** Nulo quando o pedido ficou velho enquanto estava em voo. */
    async run<T>(work: () => Promise<T>): Promise<{ value: T } | null> {
      const asked = revision;
      try {
        const value = await work();
        return asked === revision ? { value } : null;
      } catch (error) {
        if (asked === revision) {
          throw error;
        }

        return null;
      }
    },
  };
}
