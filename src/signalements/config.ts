/* Fichier généré depuis D:\Github\Signalements bda7dc6 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
/**
 * Réglages du module « Signalements » pour une SPA. Appeler configurerSignalements(...) une fois, au démarrage
 * (main.tsx), avant d'afficher un composant du module.
 */
export interface ConfigSignalements {
  /** Adresse de l'API qui porte /api/issues (vide = même origine, proxy Vite en dev). */
  apiBase: string;
  /** Code de la sous-application (SPA) envoyé avec un signalement : CAISSIER, BACKOFFICE… (facultatif). */
  app?: string;
  /** Nom de l'écran d'accueil de cette SPA, en tête de l'écran décrit (« Caissier », « Back-office »). */
  appLabel: string;
  /** Nom du dépôt, dans le message « Copié » de « Copier pour Claude » (« EOD », « PoTool »). */
  depot?: string;
  /** Libellés des sous-applications, pour l'écran de l'équipe (CAISSIER → Caissier). */
  libellesApps?: Record<string, string>;
  /** Lien vers l'objet nommé dans la référence d'un signalement (« OffreId 12 » → « #/offres/12 ») ; null = texte seul.
   *  Affiché dans l'écran de l'équipe, à côté de l'écran du signalement (Prix RTP : « ouvrir l'offre »). */
  lienReference?: (reference: string) => { href: string; libelle?: string } | null;
  /** « C'est réglé » ferme en un seul clic, sans boîte de commentaire (PO Tool #191). */
  regleEnUnClic?: boolean;
  /** « Mes signalements » : bouton « Suivant », en bas à droite, qui passe au prochain signalement attendant la personne
   *  sans rien enregistrer (PO Tool #199). */
  boutonSuivant?: boolean;
}

let courante: ConfigSignalements | null = null;

export function configurerSignalements(c: ConfigSignalements): void {
  courante = { ...c, apiBase: (c.apiBase ?? '').replace(/\/+$/, '') };
}

export function config(): ConfigSignalements {
  if (!courante) throw new Error('Signalements : configurerSignalements(...) doit être appelé au démarrage de l’application.');
  return courante;
}
