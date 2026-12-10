/* Fichier généré depuis D:\Github\Signalements 2ef0301 — ne pas modifier ici (outils\Sync-Signalements.ps1). */
// Module « Signalements » — ce qu'une application importe. Voir README.md du dépôt D:\Github\Signalements.
export { configurerSignalements, type ConfigSignalements } from './config';
export { BoutonSignaler, useMoi, useNombreOuverts } from './BoutonSignaler';
export { EcranSignalements } from './EcranSignalements';
export { FenetreSignalement, ConfirmerCorrectif, Original, PastilleStatut } from './FenetreSignalement';
export { FilEchange, type RenduClavier } from './FilEchange';
export { AnalyseDemandeur, AnalyseEquipe } from './AnalyseImpact';
export { definirEcran, noterErreur, type ErreurRecente } from './contexte';
export { apiSignalements, ErreurSignalements, type Signalement, type MessageEchange, type StatutSignalement, type TypeSignalement } from './api';
export { LIBELLE_STATUT, LIBELLE_TYPE, LIBELLE_ANALYSE, repliedSince, turnOf, waitingForMe, analyseAApprouver, dateHeure, copierTexte } from './regles';
export { rafraichir } from './donnees';
